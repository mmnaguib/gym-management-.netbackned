using gym.Data;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Dashboard)]
    public class DashboardController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IConfiguration _config;
        public DashboardController(AppDbContext context, IConfiguration config)
        {
            _context = context;
            _config = config;
        }

        // نسبة التغيير % (null لو القيمة السابقة صفر — مفيش أساس للمقارنة)
        private static decimal? Growth(decimal current, decimal previous) =>
            previous > 0 ? Math.Round((current - previous) / previous * 100, 1) : null;

        [HttpGet]
        public async Task<IActionResult> GetSummary()
        {
            var today = GymQueries.Today;
            var dayStart = AppClock.Today;
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var monthEnd = new DateTime(today.Year, today.Month, 1).AddMonths(1);
            var monthStartDate = DateOnly.FromDateTime(monthStart);
            var reminderDays = await GymQueries.GetReminderDaysAsync(_context);

            var now = AppClock.Now;
            var todayAttendance = await _context.Attendance.CountAsync(a => a.CheckInTime >= dayStart);
            // مقارنة عادلة: نفس اليوم الأسبوع اللي فات لحد نفس الساعة
            var lastWeekStart = dayStart.AddDays(-7);
            var lastWeekSameTime = now.AddDays(-7);
            var attendanceLastWeek = await _context.Attendance.CountAsync(a => a.CheckInTime >= lastWeekStart && a.CheckInTime < lastWeekSameTime);

            var staffCounts = await _context.Staffs.ExcludeSeedAdmin(_config).CountAsync(s => s.IsActive);

            var captainCounts = await _context.Staffs.CountAsync(s => s.Type == StaffType.Captain && s.IsActive);

            var activeMembers = await _context.Trainees.CountAsync(t =>
                t.IsActive && t.Subscriptions.Any(s => s.StartDate <= today && s.EndDate >= today));
            // المشتركين في نفس اليوم الشهر اللي فات
            var monthAgo = today.AddMonths(-1);
            var activeMembersMonthAgo = await _context.Trainees.CountAsync(t =>
                t.IsActive && t.Subscriptions.Any(s => s.StartDate <= monthAgo && s.EndDate >= monthAgo));

            // اللي آخر اشتراك ليهم خلص ومجددوش
            var expiredCount = await _context.Trainees.CountAsync(t =>
                t.IsActive && t.Subscriptions.Any() && !t.Subscriptions.Any(s => s.EndDate >= today));

            var newTraineesThisMonth = await _context.Trainees.CountAsync(t => t.CreatedAt >= monthStart);

            var expiring = (await GymQueries.GetRenewalsAsync(_context, reminderDays, 0))
                .Where(r => r.DaysLeft >= 0)
                .ToList();

            // إيراد الشهر مقسم: اشتراكات جديدة / تجديدات / منتجات
            var monthEntries = await RevenueQueries.GetEntriesAsync(_context, monthStart, monthEnd);
            var monthRevenue = monthEntries.Sum(e => e.Amount);
            var monthBySource = RevenueQueries.TotalsBySource(monthEntries);

            // مقارنة عادلة: نفس عدد الأيام من الشهر اللي فات (من 1 لحد نفس اليوم)
            var prevMonthStart = monthStart.AddMonths(-1);
            var prevMonthSameDay = prevMonthStart.AddDays(Math.Min(today.Day, DateTime.DaysInMonth(prevMonthStart.Year, prevMonthStart.Month)));
            var prevMonthToDate = (await RevenueQueries.GetEntriesAsync(_context, prevMonthStart, prevMonthSameDay)).Sum(e => e.Amount);
            var revenueGrowth = Growth(monthRevenue, prevMonthToDate);

            // عملاء جداد: نفس الفترة من الشهر اللي فات
            var newTraineesPrev = await _context.Trainees.CountAsync(t => t.CreatedAt >= prevMonthStart && t.CreatedAt < prevMonthSameDay);

            // إيراد النهارده مقارنة بإمبارح لحد نفس الساعة
            var todayRevenue = monthEntries.Where(e => e.Date >= dayStart).Sum(e => e.Amount);
            var yesterdayStart = dayStart.AddDays(-1);
            var yesterdaySameTime = now.AddDays(-1);
            var yesterdayRevenue = (await RevenueQueries.GetEntriesAsync(_context, yesterdayStart, yesterdaySameTime)).Sum(e => e.Amount);

            // منتجات قربت تخلص
            var lowStockCount = await _context.Products.CountAsync(p => p.AvaliableQuantity <= p.MinStock);

            var canSeeFinance =
                User.GetModulePermission(PermissionModules.Expenses) != ModulePermissions.Denied ||
                User.GetModulePermission(PermissionModules.Reports) != ModulePermissions.Denied;

            decimal? monthExpenses = null;
            decimal? prevMonthExpenses = null;
            if (canSeeFinance)
            {
                var todayDate = today;
                monthExpenses = await _context.Expenses
                    .Where(e => e.Date >= monthStartDate && e.Date <= todayDate)
                    .SumAsync(e => (decimal?)e.Amount) ?? 0;
                var prevStartDate = DateOnly.FromDateTime(prevMonthStart);
                var prevEndDate = DateOnly.FromDateTime(prevMonthSameDay);
                prevMonthExpenses = await _context.Expenses
                    .Where(e => e.Date >= prevStartDate && e.Date < prevEndDate)
                    .SumAsync(e => (decimal?)e.Amount) ?? 0;
            }
            decimal? netProfit = monthExpenses == null ? null : monthRevenue - monthExpenses.Value;
            decimal? prevNet = prevMonthExpenses == null ? null : prevMonthToDate - prevMonthExpenses.Value;

            return Ok(new
            {
                ReminderDays = reminderDays,
                TodayAttendance = todayAttendance,
                ActiveMembers = activeMembers,
                ExpiringSoonCount = expiring.Count,
                ExpiredCount = expiredCount,
                NewTraineesThisMonth = newTraineesThisMonth,
                MonthRevenue = monthRevenue,
                MonthBySource = monthBySource,
                PrevMonthToDateRevenue = prevMonthToDate,
                RevenueGrowth = revenueGrowth,
                LowStockCount = lowStockCount,
                MonthExpenses = monthExpenses,
                NetProfit = netProfit,
                // ===== مؤشرات المقارنة (% — null لو مفيش داتا للمقارنة) =====
                AttendanceLastWeek = attendanceLastWeek,
                AttendanceGrowth = Growth(todayAttendance, attendanceLastWeek),
                ActiveMembersMonthAgo = activeMembersMonthAgo,
                ActiveMembersGrowth = Growth(activeMembers, activeMembersMonthAgo),
                NewTraineesPrev = newTraineesPrev,
                NewTraineesGrowth = Growth(newTraineesThisMonth, newTraineesPrev),
                TodayRevenue = todayRevenue,
                YesterdayRevenue = yesterdayRevenue,
                TodayRevenueGrowth = Growth(todayRevenue, yesterdayRevenue),
                PrevMonthExpenses = prevMonthExpenses,
                ExpensesGrowth = monthExpenses == null ? null : Growth(monthExpenses.Value, prevMonthExpenses ?? 0),
                PrevNetProfit = prevNet,
                NetProfitGrowth = netProfit == null || prevNet == null || prevNet.Value <= 0 ? null : Growth(netProfit.Value, prevNet.Value),
                Expiring = expiring.Take(8),
                captainCounts= captainCounts,
                staffCounts= staffCounts
            });
        }
    }
}
