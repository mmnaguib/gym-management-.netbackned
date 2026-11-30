using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    /// <summary>العملاء المحتملين: تسجيل، متابعة (مكالمات/واتساب/زيارات)، وتحويلهم لعملاء</summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Leads)]
    public class LeadsController : ControllerBase
    {
        private readonly AppDbContext _context;
        public LeadsController(AppDbContext context) => _context = context;

        public static readonly Dictionary<string, string> StatusLabels = new()
        {
            [LeadStatuses.New] = "جديد",
            [LeadStatuses.Contacted] = "تم التواصل",
            [LeadStatuses.Interested] = "مهتم",
            [LeadStatuses.Trial] = "حصة تجريبية",
            [LeadStatuses.Converted] = "اشترك",
            [LeadStatuses.Lost] = "غير مهتم",
        };

        private static readonly string[] ActivityTypes = { "Call", "WhatsApp", "Visit", "Note", "StatusChange" };

        public class LeadDto
        {
            public string? Name { get; set; }
            public string? Phone { get; set; }
            public byte? Gender { get; set; }
            public string? Source { get; set; }
            public string? Status { get; set; }
            public int? InterestedPlanId { get; set; }
            public string? Notes { get; set; }
            public DateOnly? NextFollowUp { get; set; }
            public string? LostReason { get; set; }
            public bool Force { get; set; }   // تسجيل حتى لو الرقم متسجل قبل كده
        }

        public static string NormalizePhone(string? raw)
        {
            var d = new string((raw ?? "").Where(c => char.IsDigit(c) || c == '+').ToArray());
            // أرقام عربية → إنجليزي
            d = new string(d.Select(c => c >= '٠' && c <= '٩' ? (char)('0' + c - '٠') : c).ToArray());
            if (d.StartsWith("+20")) d = "0" + d[3..];
            else if (d.StartsWith("0020")) d = "0" + d[4..];
            if (d.Length == 10 && d.StartsWith("1")) d = "0" + d;
            return d;
        }

        // GET api/Leads?status=&source=&search=&due=true
        [HttpGet]
        public async Task<IActionResult> GetAll(
            [FromQuery] string? status, [FromQuery] string? source,
            [FromQuery] string? search, [FromQuery] bool due = false)
        {
            var today = AppClock.TodayDate;
            var q = _context.Leads.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(status)) q = q.Where(l => l.Status == status);
            if (!string.IsNullOrWhiteSpace(source)) q = q.Where(l => l.Source == source);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var t = search.Trim();
                q = q.Where(l => l.Name.Contains(t) || l.Phone.Contains(t) || (l.Notes != null && l.Notes.Contains(t)));
            }
            // اللي ميعاد متابعتهم النهارده أو فات
            if (due) q = q.Where(l => l.NextFollowUp != null && l.NextFollowUp <= today
                && l.Status != LeadStatuses.Converted && l.Status != LeadStatuses.Lost);

            var rows = await q
                .OrderBy(l => l.Status == LeadStatuses.Converted || l.Status == LeadStatuses.Lost)
                .ThenBy(l => l.NextFollowUp == null)
                .ThenBy(l => l.NextFollowUp)
                .ThenByDescending(l => l.CreatedAt)
                .Take(500)
                .Select(l => new
                {
                    l.Id,
                    l.Name,
                    l.Phone,
                    l.Gender,
                    l.Source,
                    l.Status,
                    l.InterestedPlanId,
                    InterestedPlanName = l.InterestedPlan != null ? l.InterestedPlan.Name : null,
                    l.Notes,
                    l.NextFollowUp,
                    l.LostReason,
                    l.ConvertedTraineeId,
                    l.CreatedAt,
                    l.LastContactAt,
                    l.StaffName,
                    ActivitiesCount = l.Activities.Count
                })
                .ToListAsync();

            // الإحصائيات على كل العملاء المحتملين (مش الفلتر)
            var counts = await _context.Leads.AsNoTracking()
                .GroupBy(l => l.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Status, x => x.Count);
            var dueCount = await _context.Leads.CountAsync(l => l.NextFollowUp != null && l.NextFollowUp <= today
                && l.Status != LeadStatuses.Converted && l.Status != LeadStatuses.Lost);
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var newThisMonth = await _context.Leads.CountAsync(l => l.CreatedAt >= monthStart);
            var total = counts.Values.Sum();
            var converted = counts.GetValueOrDefault(LeadStatuses.Converted);
            var closed = converted + counts.GetValueOrDefault(LeadStatuses.Lost);

            return Ok(new
            {
                Items = rows,
                Stats = new
                {
                    Total = total,
                    ByStatus = LeadStatuses.All.Select(s => new { Status = s, Label = StatusLabels[s], Count = counts.GetValueOrDefault(s) }),
                    Due = dueCount,
                    NewThisMonth = newThisMonth,
                    // نسبة التحويل من اللي اتقفل معاهم (اشترك أو غير مهتم)
                    ConversionRate = closed > 0 ? Math.Round((decimal)converted / closed * 100, 1) : 0
                }
            });
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> Get(int id)
        {
            var lead = await _context.Leads.AsNoTracking()
                .Include(l => l.Activities.OrderByDescending(a => a.Date))
                .Include(l => l.InterestedPlan)
                .FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound(new { message = "العميل المحتمل غير موجود" });
            return Ok(new
            {
                lead.Id,
                lead.Name,
                lead.Phone,
                lead.Gender,
                lead.Source,
                lead.Status,
                lead.InterestedPlanId,
                InterestedPlanName = lead.InterestedPlan?.Name,
                lead.Notes,
                lead.NextFollowUp,
                lead.LostReason,
                lead.ConvertedTraineeId,
                lead.CreatedAt,
                lead.LastContactAt,
                lead.StaffName,
                Activities = lead.Activities.Select(a => new { a.Id, a.Date, a.Type, a.Note, a.StaffName })
            });
        }

        private async Task<string?> ValidateAsync(LeadDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Name)) return "اكتب الاسم";
            if (dto.Name.Trim().Length > 100) return "الاسم طويل";
            var phone = NormalizePhone(dto.Phone);
            if (phone.Length < 8 || phone.Length > 20) return "رقم التليفون غير صحيح";
            if (dto.Source != null && !LeadSources.All.Contains(dto.Source)) return "مصدر غير معروف";
            if (dto.Status != null && !LeadStatuses.All.Contains(dto.Status)) return "حالة غير معروفة";
            if (dto.InterestedPlanId.HasValue && !await _context.Plans.AnyAsync(p => p.Id == dto.InterestedPlanId))
                return "الباقة غير موجودة";
            return null;
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] LeadDto dto)
        {
            var invalid = await ValidateAsync(dto);
            if (invalid != null) return BadRequest(new { message = invalid });
            var phone = NormalizePhone(dto.Phone);

            if (!dto.Force)
            {
                // الرقم متسجل كعميل محتمل مفتوح أو كعميل فعلي؟
                var existingLead = await _context.Leads.AsNoTracking()
                    .Where(l => l.Phone == phone && l.Status != LeadStatuses.Converted && l.Status != LeadStatuses.Lost)
                    .Select(l => new { l.Id, l.Name })
                    .FirstOrDefaultAsync();
                if (existingLead != null)
                    return Conflict(new { message = $"الرقم ده متسجل قبل كده باسم {existingLead.Name}", leadId = existingLead.Id });

                var trainee = await _context.Trainees.AsNoTracking()
                    .Where(t => t.Phone == phone)
                    .Select(t => new { t.Id, t.FirstName, t.LastName })
                    .FirstOrDefaultAsync();
                if (trainee != null)
                    return Conflict(new { message = $"الرقم ده لعميل مشترك: {trainee.FirstName} {trainee.LastName}", traineeId = trainee.Id });
            }

            var lead = new Lead
            {
                Name = dto.Name!.Trim(),
                Phone = phone,
                Gender = dto.Gender,
                Source = dto.Source ?? "WalkIn",
                Status = dto.Status ?? LeadStatuses.New,
                InterestedPlanId = dto.InterestedPlanId,
                Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
                NextFollowUp = dto.NextFollowUp ?? AppClock.TodayDate.AddDays(1),
                StaffName = User.StaffName(),
                CreatedAt = AppClock.Now
            };
            _context.Leads.Add(lead);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, User.StaffName(), "إضافة عميل محتمل", $"{lead.Name} — {lead.Phone}");
            return Ok(new { lead.Id, message = "تم تسجيل العميل المحتمل" });
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] LeadDto dto)
        {
            var lead = await _context.Leads.FindAsync(id);
            if (lead == null) return NotFound(new { message = "العميل المحتمل غير موجود" });
            var invalid = await ValidateAsync(dto);
            if (invalid != null) return BadRequest(new { message = invalid });

            var oldStatus = lead.Status;
            lead.Name = dto.Name!.Trim();
            lead.Phone = NormalizePhone(dto.Phone);
            lead.Gender = dto.Gender;
            lead.Source = dto.Source ?? lead.Source;
            lead.Status = dto.Status ?? lead.Status;
            lead.InterestedPlanId = dto.InterestedPlanId;
            lead.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
            lead.NextFollowUp = dto.NextFollowUp;
            lead.LostReason = lead.Status == LeadStatuses.Lost ? dto.LostReason?.Trim() : null;

            if (oldStatus != lead.Status)
                lead.Activities.Add(new LeadActivity
                {
                    Type = "StatusChange",
                    Note = $"{StatusLabels[oldStatus]} ← {StatusLabels[lead.Status]}",
                    StaffName = User.StaffName(),
                    Date = AppClock.Now
                });

            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, User.StaffName(), "تعديل عميل محتمل", $"{lead.Name} — {StatusLabels[lead.Status]}");
            return Ok(new { message = "تم الحفظ" });
        }

        public class ActivityDto
        {
            public string? Type { get; set; }          // Call / WhatsApp / Visit / Note
            public string? Note { get; set; }
            public string? NewStatus { get; set; }
            public DateOnly? NextFollowUp { get; set; }
            public bool ClearFollowUp { get; set; }
        }

        // POST api/Leads/5/activity — تسجيل متابعة (ومعاها تغيير الحالة وميعاد المتابعة الجاية)
        [HttpPost("{id:int}/activity")]
        public async Task<IActionResult> AddActivity(int id, [FromBody] ActivityDto dto)
        {
            var lead = await _context.Leads.FindAsync(id);
            if (lead == null) return NotFound(new { message = "العميل المحتمل غير موجود" });

            var type = ActivityTypes.Contains(dto.Type) ? dto.Type! : "Note";
            if (dto.NewStatus != null && !LeadStatuses.All.Contains(dto.NewStatus))
                return BadRequest(new { message = "حالة غير معروفة" });
            if (string.IsNullOrWhiteSpace(dto.Note) && dto.NewStatus == null && type == "Note")
                return BadRequest(new { message = "اكتب ملاحظة" });

            var note = dto.Note?.Trim();
            if (dto.NewStatus != null && dto.NewStatus != lead.Status)
            {
                note = $"{StatusLabels[lead.Status]} ← {StatusLabels[dto.NewStatus]}" + (string.IsNullOrEmpty(note) ? "" : $" — {note}");
                lead.Status = dto.NewStatus;
            }
            if (type is "Call" or "WhatsApp" or "Visit")
            {
                lead.LastContactAt = AppClock.Now;
                if (lead.Status == LeadStatuses.New) lead.Status = LeadStatuses.Contacted;
            }
            if (dto.ClearFollowUp || lead.Status is LeadStatuses.Converted or LeadStatuses.Lost) lead.NextFollowUp = null;
            else if (dto.NextFollowUp.HasValue) lead.NextFollowUp = dto.NextFollowUp;

            _context.LeadActivities.Add(new LeadActivity
            {
                LeadId = lead.Id,
                Type = type,
                Note = note is { Length: > 500 } ? note[..500] : note,
                StaffName = User.StaffName(),
                Date = AppClock.Now
            });
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, User.StaffName(), "متابعة عميل محتمل", $"{lead.Name} — {note}");
            return Ok(new { message = "تم تسجيل المتابعة", lead.Status, lead.NextFollowUp });
        }

        public class ConvertDto
        {
            public int TraineeId { get; set; }
        }

        // POST api/Leads/5/convert — بعد ما يتسجل كعميل
        [HttpPost("{id:int}/convert")]
        [RequireModule(PermissionModules.Leads, PermissionModules.NewTrainee)]
        public async Task<IActionResult> Convert(int id, [FromBody] ConvertDto dto)
        {
            var lead = await _context.Leads.FindAsync(id);
            if (lead == null) return NotFound(new { message = "العميل المحتمل غير موجود" });
            if (!await _context.Trainees.AnyAsync(t => t.Id == dto.TraineeId))
                return BadRequest(new { message = "العميل غير موجود" });

            var old = lead.Status;
            lead.Status = LeadStatuses.Converted;
            lead.ConvertedTraineeId = dto.TraineeId;
            lead.NextFollowUp = null;
            _context.LeadActivities.Add(new LeadActivity
            {
                LeadId = lead.Id,
                Type = "StatusChange",
                Note = $"{StatusLabels[old]} ← اشترك (عميل #{dto.TraineeId})",
                StaffName = User.StaffName(),
                Date = AppClock.Now
            });
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, User.StaffName(), "تحويل عميل محتمل لعميل", $"{lead.Name} → عميل #{dto.TraineeId}");
            return Ok(new { message = "تم تحويله لعميل" });
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var lead = await _context.Leads.FindAsync(id);
            if (lead == null) return NotFound(new { message = "العميل المحتمل غير موجود" });
            _context.Leads.Remove(lead);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, User.StaffName(), "حذف عميل محتمل", $"{lead.Name} — {lead.Phone}");
            return Ok(new { message = "تم الحذف" });
        }
    }
}
