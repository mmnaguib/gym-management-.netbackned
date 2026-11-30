using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    /// <summary>
    /// متابعة العضوية:
    ///  - تجميد الاشتراك (بيمد تاريخ النهاية، وبيمنع الحضور أثناءه)
    ///  - الأعضاء الغايبين (اشتراكهم شغال ومجوش من فترة) + تسجيل المتابعة (واتساب/مكالمة)
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Trainees, PermissionModules.Plans)]
    public class MembershipController : ControllerBase
    {
        private readonly AppDbContext _context;
        public MembershipController(AppDbContext context) => _context = context;

        private string Name =>
            User.StaffName();

        private bool IsManager =>
            User.GetModulePermission(PermissionModules.StaffPermissions) == ModulePermissions.Allowed;

        // ===================== الإعدادات =====================

        public const string AbsentDaysKey = "AbsentDaysThreshold";
        public const string AbsentMessageKey = "AbsentMessageTemplate";
        public const int DefaultAbsentDays = 7;
        public const string DefaultAbsentMessage =
            "أهلًا {name} 👋\nوحشتنا في {gym}! بقالك {days} يوم ما جيتش، واشتراكك لسه شغال لحد {end}.\nمستنيينك 💪";

        public class MembershipSettingsDto
        {
            public int AbsentDays { get; set; } = DefaultAbsentDays;
            public string AbsentMessage { get; set; } = DefaultAbsentMessage;
        }

        private async Task<MembershipSettingsDto> LoadSettingsAsync()
        {
            var raw = await _context.Settings.AsNoTracking()
                .Where(s => s.Key == AbsentDaysKey || s.Key == AbsentMessageKey)
                .ToDictionaryAsync(s => s.Key, s => s.Value);
            var dto = new MembershipSettingsDto();
            if (raw.TryGetValue(AbsentDaysKey, out var d) && int.TryParse(d, out var days) && days is >= 2 and <= 60)
                dto.AbsentDays = days;
            if (raw.TryGetValue(AbsentMessageKey, out var m) && !string.IsNullOrWhiteSpace(m))
                dto.AbsentMessage = m;
            return dto;
        }

        // GET api/Membership/settings
        [HttpGet("settings")]
        [RequireModule(PermissionModules.Trainees, PermissionModules.Plans, PermissionModules.Settings)]
        public async Task<IActionResult> GetSettings() => Ok(await LoadSettingsAsync());

        // PUT api/Membership/settings
        [HttpPut("settings")]
        [RequireModule(PermissionModules.Settings, FullAccess = true)]
        public async Task<IActionResult> UpdateSettings([FromBody] MembershipSettingsDto dto)
        {
            if (dto.AbsentDays is < 2 or > 60)
                return BadRequest(new { message = "عدد أيام الغياب لازم يكون من 2 لـ 60" });
            var message = string.IsNullOrWhiteSpace(dto.AbsentMessage) ? DefaultAbsentMessage : dto.AbsentMessage.Trim();
            if (message.Length > 1000) return BadRequest(new { message = "الرسالة طويلة" });

            var values = new Dictionary<string, string>
            {
                [AbsentDaysKey] = dto.AbsentDays.ToString(),
                [AbsentMessageKey] = message,
            };
            var keys = values.Keys.ToList();
            var existing = await _context.Settings.Where(s => keys.Contains(s.Key)).ToListAsync();
            foreach (var (key, value) in values)
            {
                var row = existing.FirstOrDefault(s => s.Key == key);
                if (row == null) _context.Settings.Add(new Setting { Key = key, Value = value });
                else row.Value = value;
            }
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم الحفظ" });
        }

        // ===================== التجميد =====================

        public static async Task<SubscriptionFreeze?> ActiveFreezeAsync(AppDbContext ctx, int subscriptionId, DateOnly day) =>
            await ctx.SubscriptionFreezes.AsNoTracking()
                .Where(f => f.SubscriptionId == subscriptionId && f.Days > 0 && f.StartDate <= day && f.EndDate >= day)
                .FirstOrDefaultAsync();

        private static object FreezeDto(SubscriptionFreeze f, DateOnly today) => new
        {
            f.Id,
            f.SubscriptionId,
            f.StartDate,
            f.EndDate,
            f.Days,
            f.Reason,
            f.StaffName,
            f.CreatedAt,
            f.EndedEarlyAt,
            f.EndedEarlyBy,
            IsActive = f.Days > 0 && f.StartDate <= today && f.EndDate >= today,
            IsUpcoming = f.Days > 0 && f.StartDate > today,
        };

        // GET api/Membership/subscriptions/{id}/freezes
        [HttpGet("subscriptions/{id:int}/freezes")]
        public async Task<IActionResult> GetFreezes(int id)
        {
            var sub = await _context.Subscriptions.AsNoTracking()
                .Where(s => s.Id == id)
                .Select(s => new { s.Id, s.StartDate, s.EndDate, Allowed = s.Plan.FreezeDaysAllowed })
                .FirstOrDefaultAsync();
            if (sub == null) return NotFound(new { message = "الاشتراك غير موجود" });

            var today = AppClock.TodayDate;
            var freezes = await _context.SubscriptionFreezes.AsNoTracking()
                .Where(f => f.SubscriptionId == id)
                .OrderByDescending(f => f.StartDate)
                .ToListAsync();
            var used = freezes.Sum(f => f.Days);

            return Ok(new
            {
                SubscriptionId = id,
                sub.EndDate,
                AllowedDays = sub.Allowed,
                UsedDays = used,
                RemainingDays = Math.Max(0, sub.Allowed - used),
                CanExceed = IsManager,
                Items = freezes.Select(f => FreezeDto(f, today))
            });
        }

        public class FreezeDto_
        {
            public DateOnly? StartDate { get; set; }
            public int Days { get; set; }
            public string Reason { get; set; } = "";
        }

        // POST api/Membership/subscriptions/{id}/freeze
        [HttpPost("subscriptions/{id:int}/freeze")]
        [RequireModule(PermissionModules.Trainees, PermissionModules.Plans, FullAccess = true)]
        public async Task<IActionResult> Freeze(int id, [FromBody] FreezeDto_ dto)
        {
            var sub = await _context.Subscriptions.Include(s => s.Plan).Include(s => s.Trainee)
                .FirstOrDefaultAsync(s => s.Id == id);
            if (sub == null) return NotFound(new { message = "الاشتراك غير موجود" });

            var today = AppClock.TodayDate;
            if (sub.EndDate < today) return BadRequest(new { message = "الاشتراك منتهي — مينفعش يتجمد" });
            if (dto.Days is < 1 or > 90) return BadRequest(new { message = "مدة التجميد من يوم لـ 90 يوم" });
            if (string.IsNullOrWhiteSpace(dto.Reason)) return BadRequest(new { message = "اكتب سبب التجميد" });

            var start = dto.StartDate ?? today;
            if (start < today) return BadRequest(new { message = "مينفعش التجميد يبدأ في يوم فات" });
            if (start > sub.EndDate) return BadRequest(new { message = "بداية التجميد بعد نهاية الاشتراك" });
            if (start < sub.StartDate) return BadRequest(new { message = "بداية التجميد قبل بداية الاشتراك" });
            var end = start.AddDays(dto.Days - 1);

            var existing = await _context.SubscriptionFreezes
                .Where(f => f.SubscriptionId == id && f.Days > 0)
                .ToListAsync();
            if (existing.Any(f => !(f.EndDate < start || f.StartDate > end)))
                return BadRequest(new { message = "فيه تجميد تاني متداخل مع الفترة دي" });

            var used = existing.Sum(f => f.Days);
            var allowed = sub.Plan.FreezeDaysAllowed;
            var exceeds = used + dto.Days > allowed;
            if (exceeds && !IsManager)
                return BadRequest(new
                {
                    message = allowed == 0
                        ? "الباقة دي مفيهاش تجميد — محتاج موافقة المدير"
                        : $"المسموح {ArabicText.Count(allowed, ArabicText.Days)} تجميد، اتبقى {Math.Max(0, allowed - used)} — الزيادة محتاجة مدير"
                });

            var freeze = new SubscriptionFreeze
            {
                SubscriptionId = id,
                StartDate = start,
                EndDate = end,
                Days = dto.Days,
                Reason = dto.Reason.Trim(),
                StaffName = Name,
                CreatedAt = AppClock.Now,
            };
            _context.SubscriptionFreezes.Add(freeze);

            var oldEnd = sub.EndDate;
            sub.EndDate = sub.EndDate.AddDays(dto.Days);
            await _context.SaveChangesAsync();

            await AuditLogger.Log(_context, Name, "تجميد اشتراك",
                $"{sub.Trainee.FirstName} {sub.Trainee.LastName} — {ArabicText.Count(dto.Days, ArabicText.Days)} من {start:yyyy-MM-dd} — النهاية {oldEnd:yyyy-MM-dd}→{sub.EndDate:yyyy-MM-dd} — {freeze.Reason}{(exceeds ? " (تخطى المسموح بموافقة مدير)" : "")}");

            return Ok(new { message = $"تم التجميد — الاشتراك بقى ينتهي {sub.EndDate:yyyy-MM-dd}", freeze = FreezeDto(freeze, today), sub.EndDate });
        }

        // POST api/Membership/freezes/{id}/end — إنهاء التجميد بدري (الأيام اللي ما اتستخدمتش بتتشال من المد)
        [HttpPost("freezes/{id:int}/end")]
        [RequireModule(PermissionModules.Trainees, PermissionModules.Plans, FullAccess = true)]
        public async Task<IActionResult> EndFreeze(int id)
        {
            var freeze = await _context.SubscriptionFreezes
                .Include(f => f.Subscription).ThenInclude(s => s.Trainee)
                .FirstOrDefaultAsync(f => f.Id == id);
            if (freeze == null) return NotFound(new { message = "التجميد غير موجود" });
            if (freeze.Days == 0 || freeze.EndedEarlyAt != null) return BadRequest(new { message = "التجميد ده اتلغى قبل كده" });

            var today = AppClock.TodayDate;
            if (freeze.EndDate < today) return BadRequest(new { message = "التجميد خلص بالفعل" });

            // الأيام اللي اتستخدمت = من البداية لحد امبارح (النهاردة العضو راجع)
            var usedDays = Math.Max(0, today.DayNumber - freeze.StartDate.DayNumber);
            var unused = freeze.Days - usedDays;

            freeze.Days = usedDays;
            freeze.EndDate = usedDays == 0 ? freeze.StartDate.AddDays(-1) : today.AddDays(-1);
            freeze.EndedEarlyAt = AppClock.Now;
            freeze.EndedEarlyBy = Name;

            var sub = freeze.Subscription;
            var oldEnd = sub.EndDate;
            sub.EndDate = sub.EndDate.AddDays(-unused);
            await _context.SaveChangesAsync();

            await AuditLogger.Log(_context, Name, usedDays == 0 ? "إلغاء تجميد" : "إنهاء تجميد بدري",
                $"{sub.Trainee.FirstName} {sub.Trainee.LastName} — اتستخدم {ArabicText.Count(usedDays, ArabicText.Days)} ورجع {ArabicText.Count(unused, ArabicText.Days)} — النهاية {oldEnd:yyyy-MM-dd}→{sub.EndDate:yyyy-MM-dd}");

            return Ok(new
            {
                message = usedDays == 0 ? "تم إلغاء التجميد" : $"تم إنهاء التجميد — اتحسب {ArabicText.Count(usedDays, ArabicText.Days)}",
                sub.EndDate
            });
        }

        // ===================== الأعضاء الغايبين =====================

        // GET api/Membership/at-risk?days=7
        // أعضاء اشتراكهم شغال (ومش متجمد) ومجوش من {days} يوم أو أكتر — أو ما جوش خالص من ساعة ما اشتركوا
        [HttpGet("at-risk")]
        [RequireModule(PermissionModules.FollowUps)]
        public async Task<IActionResult> GetAtRisk([FromQuery] int? days = null)
        {
            var settings = await LoadSettingsAsync();
            var threshold = Math.Clamp(days ?? settings.AbsentDays, 1, 120);
            var today = AppClock.TodayDate;

            var rows = await _context.Subscriptions.AsNoTracking()
                .Where(s => s.Trainee.IsActive && s.StartDate <= today && s.EndDate >= today)
                // آخر اشتراك شغال للمتدرب بس
                .Where(s => !_context.Subscriptions.Any(o =>
                    o.TraineeId == s.TraineeId && o.StartDate <= today && o.EndDate >= today && o.Id > s.Id))
                // المتجمدين مش غايبين
                .Where(s => !s.Freezes.Any(f => f.Days > 0 && f.StartDate <= today && f.EndDate >= today))
                .Select(s => new
                {
                    s.TraineeId,
                    s.Trainee.FirstName,
                    s.Trainee.LastName,
                    s.Trainee.Phone,
                    ParentPhone = s.Trainee.Parent != null ? s.Trainee.Parent.Phone : null,
                    s.Trainee.PhotoUrl,
                    SubscriptionId = s.Id,
                    PlanName = s.Plan.Name,
                    s.StartDate,
                    s.EndDate,
                    LastAttendance = s.Trainee.Attendance.Max(a => (DateTime?)a.CheckInTime),
                    LastFollowUp = _context.MemberFollowUps
                        .Where(f => f.TraineeId == s.TraineeId)
                        .OrderByDescending(f => f.Date)
                        .Select(f => new { f.Date, f.StaffName, f.Channel, f.Reason, f.Note })
                        .FirstOrDefault()
                })
                .ToListAsync();

            // أيام الإجازة (الأسبوعية والرسمية) مش بتتحسب غياب
            var calendar = await GymCalendar.LoadAsync(_context);

            var result = rows
                .Select(r =>
                {
                    var since = r.LastAttendance.HasValue ? DateOnly.FromDateTime(r.LastAttendance.Value) : r.StartDate;
                    // أيام الشغل من بعد آخر حضور (أو من بداية الاشتراك لو ما جاش خالص) لحد النهاردة
                    var countFrom = since.AddDays(1);
                    return new
                    {
                        r.TraineeId,
                        TraineeName = $"{r.FirstName} {r.LastName}",
                        Phone = string.IsNullOrWhiteSpace(r.Phone) ? r.ParentPhone : r.Phone,
                        r.PhotoUrl,
                        r.SubscriptionId,
                        r.PlanName,
                        r.EndDate,
                        DaysLeft = r.EndDate.DayNumber - today.DayNumber,
                        r.LastAttendance,
                        NeverAttended = !r.LastAttendance.HasValue,
                        DaysAbsent = countFrom > today ? 0 : calendar.OpenDays(countFrom, today),
                        r.LastFollowUp,
                        DaysSinceFollowUp = r.LastFollowUp == null ? (int?)null
                            : today.DayNumber - DateOnly.FromDateTime(r.LastFollowUp.Date).DayNumber,
                    };
                })
                .Where(r => r.DaysAbsent >= threshold)
                .OrderByDescending(r => r.DaysAbsent)
                .ToList();

            return Ok(new
            {
                Threshold = threshold,
                Message = settings.AbsentMessage,
                Total = result.Count,
                Items = result
            });
        }

        public class FollowUpDto
        {
            public int TraineeId { get; set; }
            public string Reason { get; set; } = FollowUpReasons.Absent;
            public string Channel { get; set; } = FollowUpChannels.WhatsApp;
            public string? Note { get; set; }
        }

        // POST api/Membership/follow-ups — تسجيل إننا كلمنا العضو
        [HttpPost("follow-ups")]
        [RequireModule(PermissionModules.FollowUps, PermissionModules.Trainees)]
        public async Task<IActionResult> AddFollowUp([FromBody] FollowUpDto dto)
        {
            if (!FollowUpReasons.All.Contains(dto.Reason)) return BadRequest(new { message = "سبب غير معروف" });
            if (!FollowUpChannels.All.Contains(dto.Channel)) return BadRequest(new { message = "طريقة تواصل غير معروفة" });
            if (!await _context.Trainees.AnyAsync(t => t.Id == dto.TraineeId))
                return NotFound(new { message = "العضو غير موجود" });

            var f = new MemberFollowUp
            {
                TraineeId = dto.TraineeId,
                Reason = dto.Reason,
                Channel = dto.Channel,
                Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim(),
                StaffName = Name,
                Date = AppClock.Now,
            };
            _context.MemberFollowUps.Add(f);
            await _context.SaveChangesAsync();
            return Ok(new { f.Id, f.Date, f.StaffName });
        }

        // GET api/Membership/follow-ups/{traineeId} — سجل المتابعة لعضو
        [HttpGet("follow-ups/{traineeId:int}")]
        [RequireModule(PermissionModules.FollowUps, PermissionModules.Trainees)]
        public async Task<IActionResult> GetFollowUps(int traineeId) =>
            Ok(await _context.MemberFollowUps.AsNoTracking()
                .Where(f => f.TraineeId == traineeId)
                .OrderByDescending(f => f.Date)
                .Take(30)
                .Select(f => new { f.Id, f.Date, f.Reason, f.Channel, f.Note, f.StaffName })
                .ToListAsync());
    }
}
