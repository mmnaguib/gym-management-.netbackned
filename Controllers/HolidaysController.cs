using gym.Data;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace gym.Controllers
{
    /// <summary>
    /// الإجازة الأسبوعية الثابتة (الجمعة افتراضيًا) + الإجازات الرسمية والأخرى — من شاشة الإعدادات.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Settings)]
    public class HolidaysController : ControllerBase
    {
        private readonly AppDbContext _context;
        public HolidaysController(AppDbContext context) => _context = context;

        public class WeeklyOffDto
        {
            public List<int>? Days { get; set; }
        }

        public class HolidayDto
        {
            public DateOnly From { get; set; }
            public DateOnly? To { get; set; }
            public string? Name { get; set; }
            public string? Type { get; set; }
        }

        private static object ToResponse(GymCalendar cal) => new
        {
            WeeklyOffDays = cal.WeeklyOff.Select(d => (int)d).OrderBy(d => d).ToList(),
            Holidays = cal.Holidays
                .OrderBy(h => h.From)
                .Select(h => new
                {
                    h.Id,
                    h.From,
                    h.To,
                    h.Name,
                    h.Type,
                    Days = h.To.DayNumber - h.From.DayNumber + 1,
                })
                .ToList(),
        };

        // GET api/Holidays — أي موظف يقدر يشوف الإجازات (الحضور والتقارير بيحتاجوها)
        [HttpGet]
        [SkipModuleCheck]
        public async Task<IActionResult> Get() => Ok(ToResponse(await GymCalendar.LoadAsync(_context)));

        // GET api/Holidays/check?date=2026-12-04 — هل اليوم ده إجازة؟
        [HttpGet("check")]
        [SkipModuleCheck]
        public async Task<IActionResult> Check([FromQuery] DateOnly? date)
        {
            var d = date ?? AppClock.TodayDate;
            var cal = await GymCalendar.LoadAsync(_context);
            return Ok(new { Date = d, IsClosed = cal.IsClosed(d), Reason = cal.ClosedReason(d) });
        }

        // PUT api/Holidays/weekly — أيام الإجازة الأسبوعية الثابتة (ممكن تبقى فاضية = مفيش إجازة أسبوعية)
        [HttpPut("weekly")]
        [RequireModule(PermissionModules.Settings, FullAccess = true)]
        public async Task<IActionResult> UpdateWeekly([FromBody] WeeklyOffDto dto)
        {
            var days = (dto.Days ?? new()).Distinct().ToList();
            if (days.Any(d => d < 0 || d > 6))
                return BadRequest(new { message = "يوم غير صحيح" });
            if (days.Count >= 7)
                return BadRequest(new { message = "مينفعش كل أيام الأسبوع تبقى إجازة" });

            var cal = await GymCalendar.LoadAsync(_context);
            var weekly = days.Select(d => (DayOfWeek)d).ToHashSet();
            await GymCalendar.SaveAsync(_context, weekly, cal.Holidays);
            await AuditLogger.Log(_context, User.StaffName(), "تعديل الإجازة الأسبوعية",
                weekly.Count == 0 ? "بدون إجازة أسبوعية" : string.Join("، ", weekly.Select(GymCalendar.ArabicDayName)));

            return Ok(new { message = "تم حفظ الإجازة الأسبوعية", data = ToResponse(await GymCalendar.LoadAsync(_context)) });
        }

        // POST api/Holidays — إضافة إجازة (يوم أو فترة)
        [HttpPost]
        [RequireModule(PermissionModules.Settings, FullAccess = true)]
        public async Task<IActionResult> Add([FromBody] HolidayDto dto)
        {
            var name = dto.Name?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(new { message = "اكتب اسم الإجازة" });
            if (name.Length > 100)
                return BadRequest(new { message = "اسم الإجازة طويل" });

            var type = dto.Type != null && HolidayTypes.All.Contains(dto.Type) ? dto.Type : HolidayTypes.Other;
            var to = dto.To ?? dto.From;
            if (to < dto.From)
                return BadRequest(new { message = "تاريخ النهاية قبل البداية" });
            if (to.DayNumber - dto.From.DayNumber > 60)
                return BadRequest(new { message = "الإجازة مينفعش تزيد عن ٦٠ يوم" });

            var cal = await GymCalendar.LoadAsync(_context);
            var overlap = cal.Holidays.FirstOrDefault(h => dto.From <= h.To && h.From <= to);
            if (overlap != null)
                return BadRequest(new { message = $"الفترة دي متداخلة مع إجازة \"{overlap.Name}\"" });

            var holiday = new GymHoliday
            {
                Id = cal.Holidays.Count == 0 ? 1 : cal.Holidays.Max(h => h.Id) + 1,
                From = dto.From,
                To = to,
                Name = name,
                Type = type,
            };
            cal.Holidays.Add(holiday);
            await GymCalendar.SaveAsync(_context, cal.WeeklyOff, cal.Holidays);
            await AuditLogger.Log(_context, User.StaffName(), "إضافة إجازة",
                $"{name} ({holiday.From:yyyy-MM-dd} → {holiday.To:yyyy-MM-dd})");

            return Ok(new { message = "تمت إضافة الإجازة", data = ToResponse(await GymCalendar.LoadAsync(_context)) });
        }

        // DELETE api/Holidays/5
        [HttpDelete("{id:int}")]
        [RequireModule(PermissionModules.Settings, FullAccess = true)]
        public async Task<IActionResult> Delete(int id)
        {
            var cal = await GymCalendar.LoadAsync(_context);
            var holiday = cal.Holidays.FirstOrDefault(h => h.Id == id);
            if (holiday == null) return NotFound(new { message = "الإجازة غير موجودة" });

            cal.Holidays.Remove(holiday);
            await GymCalendar.SaveAsync(_context, cal.WeeklyOff, cal.Holidays);
            await AuditLogger.Log(_context, User.StaffName(), "حذف إجازة", holiday.Name);

            return Ok(new { message = "تم حذف الإجازة", data = ToResponse(await GymCalendar.LoadAsync(_context)) });
        }
    }
}
