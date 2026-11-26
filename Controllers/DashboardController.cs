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
        public DashboardController(AppDbContext context) => _context = context;

        [HttpGet]
        public async Task<IActionResult> GetSummary()
        {
            var today = GymQueries.Today;
            var dayStart = AppClock.Today;
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var monthEnd = new DateTime(today.Year, today.Month, 1).AddMonths(1);
            var monthStartDate = DateOnly.FromDateTime(monthStart);
            var reminderDays = await GymQueries.GetReminderDaysAsync(_context);

            var todayAttendance = await _context.Attendance.CountAsync(a => a.CheckInTime >= dayStart);

            var staffCounts = await _context.Staffs.CountAsync(s => s.IsActive);

            var captainCounts = await _context.Staffs.CountAsync(s => s.Type == StaffType.Captain);

            var activeMembers = await _context.Trainees.CountAsync(t =>
                t.IsActive && t.Subscriptions.Any(s => s.StartDate <= today && s.EndDate >= today));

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
            var revenueGrowth = prevMonthToDate > 0
                ? Math.Round((monthRevenue - prevMonthToDate) / prevMonthToDate * 100, 1)
                : (decimal?)null;

            // منتجات قربت تخلص
            var lowStockCount = await _context.Products.CountAsync(p => p.AvaliableQuantity <= p.MinStock);

            var canSeeFinance =
                User.GetModulePermission(PermissionModules.Expenses) != ModulePermissions.Denied ||
                User.GetModulePermission(PermissionModules.Reports) != ModulePermissions.Denied;

            decimal? monthExpenses = null;
            if (canSeeFinance)
                monthExpenses = await _context.Expenses
                    .Where(e => e.Date >= monthStartDate)
                    .SumAsync(e => (decimal?)e.Amount) ?? 0;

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
                NetProfit = monthExpenses == null ? (decimal?)null : monthRevenue - monthExpenses.Value,
                Expiring = expiring.Take(8),
                captainCounts= captainCounts,
                staffCounts= staffCounts
            });
        }
    }
}
