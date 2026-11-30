using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Attendance)]
    public class AttendancesController : ControllerBase
    {

        protected readonly AppDbContext _context;
        public AttendancesController(AppDbContext context)
        {
            _context = context;
        }

        private string CurrentStaffName =>
            User.StaffName();

        private async Task<(bool allowed, string? reason)> CheckGenderScheduleAsync(byte gender, DateTime now)
        {
            var hasRules = await _context.GymScheduleSlots.AnyAsync(s => s.Gender == gender);
            if (!hasRules) return (true, null); // مفيش جدول متحدد لجنسه = مفيش قيد خالص

            var nowTime = now.TimeOfDay;
            var todaySlots = await _context.GymScheduleSlots
                .Where(s => s.Gender == gender && s.DayOfWeek == now.DayOfWeek)
                .ToListAsync();

            foreach (var slot in todaySlots)
            {
                bool inRange = slot.EndTime >= slot.StartTime
                    ? nowTime >= slot.StartTime && nowTime <= slot.EndTime
                    : nowTime >= slot.StartTime || nowTime <= slot.EndTime; // فترة عدّت نص الليل

                if (inRange) return (true, null);
            }
            return (false, "مش معاد الجيم بتاعك دلوقتي — راجع جدول المواعيد");
        }
        // يوم الإجازة الأسبوعية أو إجازة رسمية/أخرى من الإعدادات → مفيش تسجيل حضور
        private async Task<string?> ClosedTodayReasonAsync()
        {
            var cal = await GymCalendar.LoadAsync(_context);
            return cal.ClosedReason(AppClock.TodayDate);
        }

        private bool CanManage =>
            string.Equals(User.FindFirst("staffType")?.Value, StaffType.Manager.ToString(), StringComparison.OrdinalIgnoreCase);

        [HttpPost("scan")]
        [RequireModule(PermissionModules.Attendance, FullAccess = true)]
        public async Task<IActionResult> ScanCard(ScanCardDto dto)
        {
            var trainee = await _context.Trainees
                .Include(t => t.Subscriptions.OrderByDescending(s => s.EndDate).Take(1))
                    .ThenInclude(s => s.Plan)
                .FirstOrDefaultAsync(t => t.CardNumber == dto.CardNumber);
            if (trainee == null) return NotFound("كارت غير معروف");
            var closedReason = await ClosedTodayReasonAsync();
            if (closedReason != null) return BadRequest(new { message = $"الجيم مقفول النهاردة ({closedReason})" });

            var (allowed, reason) = await CheckGenderScheduleAsync(trainee.Gender, AppClock.Now);
            if (!allowed) return BadRequest(new { message = reason });

            var today = AppClock.TodayDate;
            var alreadyToday = await _context.Attendance
                .AnyAsync(a => a.TraineeId == trainee.Id && DateOnly.FromDateTime(a.CheckInTime) == today);
            if (alreadyToday) return BadRequest("تم تسجيل الحضور لهذا العميل اليوم بالفعل");

            var sub = trainee.Subscriptions.FirstOrDefault();
            if (sub == null) return BadRequest("لا يوجد اشتراك مسجل لهذا العميل");

            // الاشتراك متجمد → مفيش حضور لحد ما التجميد يخلص أو يتلغى
            var freeze = await MembershipController.ActiveFreezeAsync(_context, sub.Id, AppClock.TodayDate);
            if (freeze != null)
                return BadRequest(new { message = $"اشتراك {trainee.FirstName} متجمد لحد {freeze.EndDate:dd/MM} — لو رجع بدري الغي التجميد من صفحته" });

            var status = sub != null && sub.EndDate >= today ? "active" : "expired";

            var attendance = new Attendance
            {
                TraineeId = trainee.Id,
                SubscriptionId = sub.Id,
                CheckInTime = AppClock.Now,
                Method = "Card",
                RecordedByUserId = null,
            };

            _context.Attendance.Add(attendance);

            if (sub.RemainingSessions <= 0)
                return BadRequest("عذراً، لقد نفدت جميع الجلسات المتاحة في هذا الاشتراك");

            // خصم جلسة من المتبقي فقط
            sub.RemainingSessions -= 1;
            _context.Subscriptions.Update(sub);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                AttendanceId = attendance.Id,
                TraineeId = trainee.Id,
                TraineeName = $"{trainee.FirstName} {trainee.LastName}",
                trainee.PhotoUrl,
                PlanName = sub?.Plan.Name ?? "",
                EndDate = sub?.EndDate,
                RemainingSessions = sub.RemainingSessions,
                Status = status
            });
        }
        [HttpPost("manual")]
        [RequireModule(PermissionModules.Attendance, FullAccess = true)]
        public async Task<IActionResult> ManualCheckIn(ManualCheckInDto dto)
        {
            var trainee = await _context.Trainees
                    .Include(t => t.Subscriptions.OrderByDescending(s => s.EndDate).Take(1))
                        .ThenInclude(s => s.Plan)
                    .FirstOrDefaultAsync(t => t.Id == dto.TraineeId); 
            if (trainee == null) return NotFound("Trainee not found");
            var closedReason = await ClosedTodayReasonAsync();
            if (closedReason != null) return BadRequest(new { message = $"الجيم مقفول النهاردة ({closedReason})" });

            var (allowed, reason) = await CheckGenderScheduleAsync(trainee.Gender, AppClock.Now);
            if (!allowed) return BadRequest(new { message = reason });

            var sub = trainee.Subscriptions.FirstOrDefault();
            if (sub == null) return BadRequest("لا يوجد اشتراك مسجل لهذا العميل");

            // الاشتراك متجمد → مفيش حضور لحد ما التجميد يخلص أو يتلغى
            var freeze = await MembershipController.ActiveFreezeAsync(_context, sub.Id, AppClock.TodayDate);
            if (freeze != null)
                return BadRequest(new { message = $"اشتراك {trainee.FirstName} متجمد لحد {freeze.EndDate:dd/MM} — لو رجع بدري الغي التجميد من صفحته" });

            var today = AppClock.TodayDate;
            var alreadyToday = await _context.Attendance
                .AnyAsync(a => a.TraineeId == trainee.Id && DateOnly.FromDateTime(a.CheckInTime) == today);
            if (alreadyToday) return BadRequest("تم تسجيل الحضور لهذا العميل اليوم بالفعل");

            var attendance = new Attendance
            {
                TraineeId = trainee.Id,
                SubscriptionId = sub.Id,              // ← ده اللي كان ناقص
                CheckInTime = AppClock.Now,
                Method = "Manual",
                RecordedByUserId = CurrentStaffName,
            };
            _context.Attendance.Add(attendance);
            if (sub.RemainingSessions <= 0)
                return BadRequest("عذراً، لقد نفدت جميع الجلسات المتاحة في هذا الاشتراك");

            // خصم جلسة من المتبقي فقط
            sub.RemainingSessions -= 1;
            _context.Subscriptions.Update(sub);
            await _context.SaveChangesAsync();

            return Ok(new { attendance.Id });
        }

        [HttpGet("today")]
        [RequireModule(PermissionModules.Attendance, PermissionModules.Dashboard)]
        public async Task<IActionResult> GetToday()
        {
            var today = AppClock.TodayDate;
            var canCancel = CanManage; // المدير فقط حسب الدليل

            return Ok(await _context.Attendance
                .Where(a => DateOnly.FromDateTime(a.CheckInTime) == today)
                .OrderByDescending(a => a.CheckInTime)
                .Select(a => new
                {
                    a.Id,
                    TraineeName = a.Trainee.FirstName + " " + a.Trainee.LastName,
                    a.CheckInTime,
                    a.Method,
                    a.RecordedByUserId,
                    CanCancel = canCancel
                })
                .ToListAsync());
        }

        [HttpDelete("{id}")]
        [RequireModule(PermissionModules.Attendance, FullAccess = true)]
        public async Task<IActionResult> Cancel(int id)
        {
            if (!CanManage) return Forbid();

            var attendance = await _context.Attendance.FindAsync(id);
            if (attendance == null) return NotFound();

            _context.Attendance.Remove(attendance);
            await _context.SaveChangesAsync();
            return NoContent();
        }

        [HttpGet("trainee/{id}")]
        [RequireModule(PermissionModules.Attendance, PermissionModules.Trainees)]
        public async Task<IActionResult> GetTraineeAttenadnce(int id, [FromQuery] int year, [FromQuery] int month)
        {
            var start = new DateTime(year, month, 1);
            var end = start.AddMonths(1);

            var dates = _context.Attendance
                .Where(s => s.TraineeId == id && s.CheckInTime >= start && s.CheckInTime < end)
                .Select(s => s.CheckInTime)
                .ToList();

            // Use capital "MM" for months, and lowercase "mm" for minutes
            return Ok(dates.Select(d => DateOnly.FromDateTime(d).ToString("yyyy-MM-dd")).Distinct());
        }
    }
}