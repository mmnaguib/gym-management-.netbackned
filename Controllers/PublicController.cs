using gym.Data;
using gym.Data.Models;
using gym.Eums;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    // بيانات الصفحة العامة للجيم (من غير تسجيل دخول): الباقات والكباتن وبيانات التواصل
    [Route("api/[controller]")]
    [ApiController]
    [AllowAnonymous]
    public class PublicController : ControllerBase
    {
        private readonly AppDbContext _context;
        public PublicController(AppDbContext context) => _context = context;

        [HttpGet("gym")]
        public async Task<IActionResult> GetGym()
        {
            var s = await _context.Settings.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Value);
            string? Get(string key) => s.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

            var today = AppClock.TodayDate;
            var running = await OfferQueries.RunningOffersAsync(_context, today);

            var planRows = await _context.Plans.AsNoTracking().Where(p => p.IsActive).ToListAsync();
            var plans = planRows
                .OrderBy(p => p.ApproxDays).ThenBy(p => p.Price)
                .Select(p =>
                {
                    var best = OfferQueries.Best(running, p.Id, p.Price);
                    return new
                    {
                        p.Id,
                        p.Name,
                        p.Price,
                        p.DurationInMonths,
                        p.DurationUnit,
                        p.Description,
                        p.SessionsPerWeek,
                        p.TotalSessions,
                        p.FreezeDaysAllowed,
                        OfferPrice = best?.FinalPrice,
                        OfferName = best?.Offer.Name,
                        OfferLabel = best == null ? null : OfferQueries.DiscountLabel(best.Offer),
                        OfferEndDate = best?.Offer.EndDate
                    };
                })
                .ToList();

            var captains = await _context.Staffs.AsNoTracking()
                .Where(c => c.Type == StaffType.Captain && c.IsActive)
                .Select(c => new { c.Id, c.FirstName, c.LastName, c.Bio })
                .ToListAsync();

            // مواعيد الجيم (شباب/بنات) والإجازات الجاية
            var slots = await _context.GymScheduleSlots.AsNoTracking()
                .OrderBy(x => x.DayOfWeek).ThenBy(x => x.Gender).ThenBy(x => x.StartTime)
                .Select(x => new { DayOfWeek = (int)x.DayOfWeek, x.Gender, x.StartTime, x.EndTime })
                .ToListAsync();
            var calendar = await GymCalendar.LoadAsync(_context);

            var activeMembers = await _context.Trainees.CountAsync(t =>
                t.IsActive && t.Subscriptions.Any(x => x.StartDate <= today && x.EndDate >= today));

            return Ok(new
            {
                GymName = Get(SettingKeys.GymName),
                GymAddress = Get(SettingKeys.GymAddress),
                GymPhone = Get(SettingKeys.GymPhone),
                LogoUrl = Get(SettingKeys.GymLogo),
                PrimaryColor = Get(SettingKeys.PrimaryColor),
                About = Get(SettingKeys.GymAbout),
                WorkingHours = Get(SettingKeys.WorkingHours),
                WhatsAppNumber = Get(SettingKeys.WhatsAppNumber) ?? Get(SettingKeys.GymPhone),
                FacebookUrl = Get(SettingKeys.FacebookUrl),
                InstagramUrl = Get(SettingKeys.InstagramUrl),
                Plans = plans,
                Captains = captains,
                Schedule = slots,
                WeeklyOffDays = calendar.WeeklyOff.Select(d => (int)d).OrderBy(d => d),
                UpcomingHolidays = calendar.Holidays
                    .Where(h => h.To >= today && h.From <= today.AddDays(30))
                    .OrderBy(h => h.From)
                    .Select(h => new { h.Name, h.From, h.To }),
                ClosedToday = calendar.ClosedReason(today),
                // بنعرض العدد بس لو كبير كفاية يبقى دليل ثقة
                ActiveMembers = activeMembers >= 20 ? activeMembers : (int?)null,
            });
        }

        public class PublicLeadDto
        {
            public string? Name { get; set; }
            public string? Phone { get; set; }
            public byte? Gender { get; set; }
            public int? PlanId { get; set; }
            public string? Message { get; set; }
            public bool Trial { get; set; }       // عايز حصة تجريبية
            public string? Website { get; set; }  // فخ للبوتات (لازم يفضل فاضي)
        }

        // حد بسيط: 5 طلبات في الساعة لكل IP
        private static readonly ConcurrentDictionary<string, List<DateTime>> LeadHits = new();

        // POST api/Public/lead — فورم "احجز حصة تجريبية / كلمنا" في الصفحة العامة → عميل محتمل
        [HttpPost("lead")]
        public async Task<IActionResult> CreateLead([FromBody] PublicLeadDto dto)
        {
            if (!string.IsNullOrEmpty(dto.Website)) return Ok(new { message = "تم استلام طلبك" });

            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var now = DateTime.UtcNow;
            var hits = LeadHits.GetOrAdd(ip, _ => new List<DateTime>());
            lock (hits)
            {
                hits.RemoveAll(t => t < now.AddHours(-1));
                if (hits.Count >= 5)
                    return StatusCode(429, new { message = "تم إرسال طلبات كثيرة — حاول لاحقًا أو راسلنا على واتساب" });
                hits.Add(now);
            }

            var name = dto.Name?.Trim() ?? "";
            var phone = LeadsController.NormalizePhone(dto.Phone);
            if (name.Length < 2 || name.Length > 100) return BadRequest(new { message = "من فضلك اكتب اسمك" });
            if (phone.Length < 10 || phone.Length > 15) return BadRequest(new { message = "من فضلك اكتب رقم موبايل صحيح" });

            int? planId = dto.PlanId.HasValue && await _context.Plans.AnyAsync(p => p.Id == dto.PlanId && p.IsActive)
                ? dto.PlanId : null;
            var message = dto.Message?.Trim();
            var note = (dto.Trial ? "طلب حصة تجريبية من الموقع" : "طلب تواصل من الموقع")
                + (string.IsNullOrEmpty(message) ? "" : $": {(message.Length > 400 ? message[..400] : message)}");

            // لو نفس الرقم متسجل ومفتوح → نضيف متابعة بدل ما نكرر
            var existing = await _context.Leads
                .FirstOrDefaultAsync(l => l.Phone == phone && l.Status != LeadStatuses.Converted && l.Status != LeadStatuses.Lost);
            if (existing != null)
            {
                existing.NextFollowUp = AppClock.TodayDate;
                if (planId.HasValue) existing.InterestedPlanId = planId;
                _context.LeadActivities.Add(new LeadActivity
                {
                    LeadId = existing.Id, Type = "Note", Note = note, StaffName = "الموقع", Date = AppClock.Now
                });
            }
            else
            {
                _context.Leads.Add(new Lead
                {
                    Name = name,
                    Phone = phone,
                    Gender = dto.Gender is 0 or 1 ? dto.Gender : null,
                    Source = "Website",
                    Status = dto.Trial ? LeadStatuses.Trial : LeadStatuses.New,
                    InterestedPlanId = planId,
                    Notes = note.Length > 500 ? note[..500] : note,
                    NextFollowUp = AppClock.TodayDate,
                    StaffName = "الموقع",
                    CreatedAt = AppClock.Now
                });
            }
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم استلام طلبك — سنتواصل معك في أقرب وقت" });
        }
    }
}
