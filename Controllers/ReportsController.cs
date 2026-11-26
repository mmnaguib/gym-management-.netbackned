using gym.Data;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Reports)]
    public class ReportsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        public ReportsController (AppDbContext context)
        {
            _context = context;
        }
        private static readonly string[] DayNames = { "أحد", "اثنين", "ثلاثاء", "أربعاء", "خميس", "جمعة", "سبت" };
        private static readonly string[] MonthNames =
            { "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر" };

        // بداية الأسبوع في مصر = السبت
        private static DateOnly WeekStart(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 1) % 7));

        private static (DateOnly key, string label) Bucket(DateOnly d, string groupBy) => groupBy switch
        {
            "weekly" => (WeekStart(d), $"أسبوع {WeekStart(d).Day}/{WeekStart(d).Month}"),
            "monthly" => (new DateOnly(d.Year, d.Month, 1), $"{MonthNames[d.Month - 1]} {d.Year}"),
            _ => (d, $"{DayNames[(int)d.DayOfWeek]} {d.Day}/{d.Month}")
        };

        private static decimal Growth(decimal current, decimal previous) =>
            previous > 0 ? Math.Round((current - previous) / previous * 100, 1) : (current > 0 ? 100 : 0);

        // GET api/Reports/revenue?from=2026-11-01&to=2026-11-30&groupBy=daily|weekly|monthly
        // الإيراد كله (اشتراكات جديدة + تجديدات + منتجات) مقسم حسب المصدر، ومقارن بالفترة اللي قبلها
        [HttpGet("revenue")]
        public async Task<IActionResult> GetRevenueReport([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string groupBy = "daily")
        {
            if (to < from) return BadRequest(new { message = "تاريخ النهاية قبل البداية" });
            groupBy = groupBy is "weekly" or "monthly" ? groupBy : "daily";

            var start = from.ToDateTime(TimeOnly.MinValue);
            var end = to.ToDateTime(TimeOnly.MinValue).AddDays(1);

            // الفترة السابقة بنفس الطول (للمقارنة)
            var spanDays = to.DayNumber - from.DayNumber + 1;
            var prevStart = start.AddDays(-spanDays);

            var entries = await RevenueQueries.GetEntriesAsync(_context, start, end);
            var prevEntries = await RevenueQueries.GetEntriesAsync(_context, prevStart, start);

            var total = entries.Sum(e => e.Amount);
            var prevTotal = prevEntries.Sum(e => e.Amount);
            var count = entries.Count(e => !e.IsRefund);

            // ===== حسب المصدر =====
            var prevBySource = RevenueQueries.TotalsBySource(prevEntries).ToDictionary(x => x.Source, x => x.Amount);
            var bySource = RevenueQueries.TotalsBySource(entries).Select(x => new
            {
                x.Source,
                x.Label,
                x.Amount,
                x.Count,
                x.Percent,
                x.Average,
                PreviousAmount = prevBySource[x.Source],
                Growth = Growth(x.Amount, prevBySource[x.Source])
            }).ToList();

            // ===== الرسم البياني: كل فترة فيها قيمة لكل مصدر (حتى الفترات الصفر) =====
            var buckets = new List<(DateOnly key, string label)>();
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                var b = Bucket(d, groupBy);
                if (buckets.Count == 0 || buckets[^1].key != b.key) buckets.Add(b);
            }
            var grouped = entries
                .GroupBy(e => Bucket(DateOnly.FromDateTime(e.Date), groupBy).key)
                .ToDictionary(g => g.Key, g => g.ToList());

            var points = buckets.Select(b =>
            {
                var items = grouped.TryGetValue(b.key, out var l) ? l : new List<RevenueEntry>();
                return new
                {
                    b.label,
                    Date = b.key,
                    Amount = items.Sum(e => e.Amount),
                    NewSubscription = items.Where(e => e.Source == RevenueSources.NewSubscription).Sum(e => e.Amount),
                    Renewal = items.Where(e => e.Source == RevenueSources.Renewal).Sum(e => e.Amount),
                    Product = items.Where(e => e.Source == RevenueSources.Product).Sum(e => e.Amount),
                };
            }).ToList();

            var best = points.Where(p => p.Amount > 0).OrderByDescending(p => p.Amount).FirstOrDefault();

            // ===== حسب طريقة الدفع (الاشتراكات والمنتجات مع بعض) =====
            var byMethod = entries
                .GroupBy(e => RevenueQueries.MethodLabel(e.PaymentMethod))
                .Select(g => new
                {
                    Method = g.Key,
                    Amount = g.Sum(x => x.Amount),
                    Percent = total > 0 ? Math.Round(g.Sum(x => x.Amount) / total * 100) : 0
                })
                .OrderByDescending(x => x.Amount)
                .ToList();

            // ===== الاشتراكات حسب الباقة (جديد / تجديد) — استعلامين بدل استعلام لكل اشتراك =====
            var subsInRange = await _context.Subscriptions.AsNoTracking()
                .Where(s => s.StartDate >= from && s.StartDate <= to)
                .Select(s => new { s.Id, s.TraineeId, PlanName = s.Plan.Name, s.Price })
                .ToListAsync();
            var traineeIds = subsInRange.Select(s => s.TraineeId).Distinct().ToList();
            var firstSubId = await _context.Subscriptions.AsNoTracking()
                .Where(s => traineeIds.Contains(s.TraineeId))
                .GroupBy(s => s.TraineeId)
                .Select(g => new { TraineeId = g.Key, FirstId = g.Min(x => x.Id) })
                .ToDictionaryAsync(x => x.TraineeId, x => x.FirstId);

            var byPlan = subsInRange
                .GroupBy(s => s.PlanName)
                .Select(g => new
                {
                    PlanName = g.Key,
                    NewCount = g.Count(s => firstSubId[s.TraineeId] == s.Id),
                    RenewedCount = g.Count(s => firstSubId[s.TraineeId] != s.Id),
                    Revenue = g.Sum(s => s.Price)
                })
                .OrderByDescending(x => x.Revenue)
                .ToList();

            // ===== المنتجات: الأكثر مبيعًا والربح الإجمالي =====
            var productItems = await _context.ProductSales.AsNoTracking()
                .Where(s => s.Date >= start && s.Date < end)
                .SelectMany(s => s.Items)
                .Select(i => new
                {
                    i.ProductId,
                    i.Product.Name,
                    i.Quantity,
                    i.UnitPriceAtSale,
                    UnitCost = i.UnitCostAtSale > 0 ? i.UnitCostAtSale : i.Product.PurchasePrice
                })
                .ToListAsync();

            // مرتجعات المنتجات في نفس الفترة → سطور بالسالب عشان الأرقام تبقى صافية
            var refundedItems = await _context.RefundItems.AsNoTracking()
                .Where(i => i.Refund.Date >= start && i.Refund.Date < end)
                .Select(i => new
                {
                    i.ProductId,
                    i.Product.Name,
                    Quantity = -i.Quantity,
                    UnitPriceAtSale = i.UnitPrice,
                    UnitCost = i.UnitCost
                })
                .ToListAsync();
            productItems.AddRange(refundedItems);

            var topProducts = productItems
                .GroupBy(i => new { i.ProductId, i.Name })
                .Select(g => new
                {
                    g.Key.ProductId,
                    g.Key.Name,
                    Quantity = g.Sum(x => x.Quantity),
                    Revenue = g.Sum(x => x.UnitPriceAtSale * x.Quantity),
                    Profit = g.Sum(x => (x.UnitPriceAtSale - x.UnitCost) * x.Quantity)
                })
                .OrderByDescending(x => x.Revenue)
                .Take(10)
                .ToList();

            var productsRevenue = productItems.Sum(i => i.UnitPriceAtSale * i.Quantity);
            var productsCost = productItems.Sum(i => i.UnitCost * i.Quantity);

            return Ok(new
            {
                TotalRevenue = total,
                PreviousRevenue = prevTotal,
                Growth = Growth(total, prevTotal),
                PaymentsCount = count,
                AveragePayment = count > 0 ? Math.Round(total / count, 2) : 0,
                BestDay = best == null ? null : new { Label = best.label, best.Amount },
                GroupBy = groupBy,
                Points = points,
                BySource = bySource,
                ByMethod = byMethod,
                ByPlan = byPlan,
                Products = new
                {
                    Revenue = productsRevenue,
                    Cost = productsCost,
                    GrossProfit = productsRevenue - productsCost,
                    Margin = productsRevenue > 0 ? Math.Round((productsRevenue - productsCost) / productsRevenue * 100, 1) : 0,
                    Top = topProducts
                }
            });
        }

        [HttpGet("attendance")]
        public async Task<IActionResult> GetAttendanceReport([FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var start = from.ToDateTime(TimeOnly.MinValue);
            var end = to.ToDateTime(TimeOnly.MinValue).AddDays(1);

            var records = await _context.Attendance
                .Where(a => a.CheckInTime >= start && a.CheckInTime < end)
                .Select(a => new { a.CheckInTime, a.Method })
                .ToListAsync();

            var dayNames = new[] { "أحد", "اثنين", "ثلاثاء", "أربعاء", "خميس", "جمعة", "سبت" };

            var daily = records
                .GroupBy(r => DateOnly.FromDateTime(r.CheckInTime))
                .Select(g => new { Date = g.Key, Count = g.Count() })
                .OrderBy(g => g.Date)
                .ToList();

            var points = daily.Select(d => new { Label = dayNames[(int)d.Date.DayOfWeek], Amount = d.Count });
            var best = daily.OrderByDescending(d => d.Count).FirstOrDefault();
            var daysSpan = Math.Max(1, to.DayNumber - from.DayNumber + 1);

            var byMethod = records
                .GroupBy(r => r.Method)
                .Select(g => new
                {
                    Method = g.Key == "Card" ? "كارت" : "يدوي",
                    Amount = g.Count(),
                    Percent = records.Count > 0 ? Math.Round((decimal)g.Count() / records.Count * 100) : 0
                });

            return Ok(new
            {
                TotalAttendance = records.Count,
                DailyAverage = (decimal)records.Count / daysSpan,
                BestDay = best == null ? null : new { Label = dayNames[(int)best.Date.DayOfWeek], Amount = best.Count },
                Points = points,
                ByMethod = byMethod
            });
        }

        [HttpGet("subscriptions")]
        public async Task<IActionResult> GetSubscriptionsReport([FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var subs = await _context.Subscriptions
                .Where(s => s.StartDate >= from && s.StartDate <= to)
                .Select(s => new { s.TraineeId, PlanName = s.Plan.Name, s.StartDate, s.Price })
                .ToListAsync();

            var traineeIds = subs.Select(s => s.TraineeId).Distinct().ToList();

            // أول اشتراك لكل متدرب (بما فيهم اللي قبل الفترة) — استعلام واحد بدل loop
            var earliestStart = await _context.Subscriptions
                .Where(s => traineeIds.Contains(s.TraineeId))
                .GroupBy(s => s.TraineeId)
                .Select(g => new { TraineeId = g.Key, FirstStart = g.Min(x => x.StartDate) })
                .ToDictionaryAsync(x => x.TraineeId, x => x.FirstStart);

            var dayNames = new[] { "أحد", "اثنين", "ثلاثاء", "أربعاء", "خميس", "جمعة", "سبت" };
            var points = subs
                .GroupBy(s => s.StartDate)
                .Select(g => new { Label = dayNames[(int)g.Key.DayOfWeek], Amount = g.Count() })
                .ToList();

            var expiredCount = await _context.Subscriptions
                .CountAsync(s => s.EndDate >= from && s.EndDate <= to);

            var byPlan = subs
                .GroupBy(s => s.PlanName)
                .Select(g => new
                {
                    PlanName = g.Key,
                    NewCount = g.Count(s => earliestStart[s.TraineeId] == s.StartDate),
                    RenewedCount = g.Count(s => earliestStart[s.TraineeId] != s.StartDate),
                    Revenue = g.Sum(s => s.Price)
                });

            return Ok(new
            {
                NewCount = subs.Count(s => earliestStart[s.TraineeId] == s.StartDate),
                RenewedCount = subs.Count(s => earliestStart[s.TraineeId] != s.StartDate),
                ExpiredCount = expiredCount,
                Points = points,
                ByPlan = byPlan
            });
        }

        // الأرباح: الإيراد (اشتراكات + تجديدات + منتجات) - المصروفات في الفترة
        [HttpGet("profit")]
        public async Task<IActionResult> GetProfitReport([FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var start = from.ToDateTime(TimeOnly.MinValue);
            var end = to.ToDateTime(TimeOnly.MinValue).AddDays(1);

            var entries = await RevenueQueries.GetEntriesAsync(_context, start, end);
            var totalRevenue = entries.Sum(e => e.Amount);
            var productsCost = entries.Where(e => e.Source == RevenueSources.Product).Sum(e => e.Cost ?? 0);
            var productsRevenue = entries.Where(e => e.Source == RevenueSources.Product).Sum(e => e.Amount);

            var expenses = await _context.Expenses
                .Where(e => e.Date >= from && e.Date <= to)
                .Select(e => new { e.Category, e.Amount })
                .ToListAsync();

            var totalExpenses = expenses.Sum(e => e.Amount);
            var net = totalRevenue - totalExpenses;

            var byCategory = expenses
                .GroupBy(e => e.Category)
                .Select(g => new
                {
                    Category = g.Key,
                    Amount = g.Sum(x => x.Amount),
                    Percent = totalExpenses > 0 ? Math.Round(g.Sum(x => x.Amount) / totalExpenses * 100) : 0
                })
                .OrderByDescending(x => x.Amount);

            return Ok(new
            {
                Revenue = totalRevenue,
                TotalRevenue = totalRevenue,
                Expenses = totalExpenses,
                NetProfit = net,
                Margin = totalRevenue > 0 ? Math.Round(net / totalRevenue * 100) : 0,
                BySource = RevenueQueries.TotalsBySource(entries),
                // تكلفة البضاعة المباعة — للعرض بس (لو مشتريات البضاعة بتتسجل كمصروف، متتخصمش مرتين)
                ProductsCost = productsCost,
                ProductsGrossProfit = productsRevenue - productsCost,
                ByCategory = byCategory
            });
        }

        public class AbsenceRowDto
        {
            public int TraineeId { get; set; }
            public string TraineeName { get; set; } = "";
            public string? Phone { get; set; }
            public int AbsentDays { get; set; }
            public DateTime? LastAttendance { get; set; }
        }

        [HttpGet("absences")]
        public async Task<IActionResult> GetAbsencesReport([FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var subs = await _context.Subscriptions
                .Where(s => s.StartDate <= to && s.EndDate >= from)
                .Select(s => new { s.TraineeId, s.StartDate, s.EndDate })
                .ToListAsync();

            var traineeIds = subs.Select(s => s.TraineeId).Distinct().ToList();
            var rangeStart = from.ToDateTime(TimeOnly.MinValue);
            var rangeEnd = to.ToDateTime(TimeOnly.MinValue).AddDays(1);

            var attendanceDates = await _context.Attendance
                .Where(a => traineeIds.Contains(a.TraineeId) && a.CheckInTime >= rangeStart && a.CheckInTime < rangeEnd)
                .Select(a => new { a.TraineeId, Date = DateOnly.FromDateTime(a.CheckInTime) })
                .ToListAsync();
            var attendanceSet = attendanceDates.Select(a => (a.TraineeId, a.Date)).ToHashSet();

            var lastAttendance = await _context.Attendance
                .Where(a => traineeIds.Contains(a.TraineeId))
                .GroupBy(a => a.TraineeId)
                .Select(g => new { TraineeId = g.Key, Last = g.Max(x => x.CheckInTime) })
                .ToDictionaryAsync(x => x.TraineeId, x => x.Last);

            var traineesDict = await _context.Trainees
                .Where(t => traineeIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => new { t.FirstName, t.LastName, t.Phone });

            var result = new List<AbsenceRowDto>();
            foreach (var group in subs.GroupBy(s => s.TraineeId))
            {
                int absentDays = 0;
                foreach (var sub in group)
                {
                    var start = sub.StartDate < from ? from : sub.StartDate;
                    var end = sub.EndDate > to ? to : sub.EndDate;
                    for (var d = start; d <= end; d = d.AddDays(1))
                    {
                        if (d.DayOfWeek == DayOfWeek.Friday) continue; // إجازة الجيم
                        if (!attendanceSet.Contains((group.Key, d))) absentDays++;
                    }
                }

                if (absentDays == 0 || !traineesDict.TryGetValue(group.Key, out var t)) continue;

                result.Add(new AbsenceRowDto
                {
                    TraineeId = group.Key,
                    TraineeName = $"{t.FirstName} {t.LastName}",
                    Phone = t.Phone,
                    AbsentDays = absentDays,
                    LastAttendance = lastAttendance.TryGetValue(group.Key, out var l) ? l : null
                });
            }

            return Ok(result.OrderByDescending(r => r.AbsentDays).Take(20));
        }
    }
}
