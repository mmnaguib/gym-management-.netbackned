using ClosedXML.Excel;
using gym.Data;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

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
            if (to < from) return BadRequest(new { message = "تاريخ النهاية قبل البداية" });

            var start = from.ToDateTime(TimeOnly.MinValue);
            var end = to.ToDateTime(TimeOnly.MinValue).AddDays(1);

            var records = await _context.Attendance.AsNoTracking()
                .Where(a => a.CheckInTime >= start && a.CheckInTime < end)
                .Select(a => new { a.CheckInTime, a.Method })
                .ToListAsync();

            var calendar = await GymCalendar.LoadAsync(_context);
            var byDay = records
                .GroupBy(r => DateOnly.FromDateTime(r.CheckInTime))
                .ToDictionary(g => g.Key, g => g.Count());

            // كل يوم في الفترة (حتى الأيام الصفر) — أيام الإجازة بتظهر بس لو حد سجّل فيها
            var lastDay = to > AppClock.TodayDate ? AppClock.TodayDate : to;
            var points = new List<object>();
            for (var d = from; d <= lastDay; d = d.AddDays(1))
            {
                var count = byDay.GetValueOrDefault(d);
                var closed = calendar.IsClosed(d);
                if (closed && count == 0) continue;
                points.Add(new
                {
                    Label = $"{DayNames[(int)d.DayOfWeek]} {d.Day}/{d.Month}",
                    Date = d,
                    Amount = count,
                    IsHoliday = closed
                });
            }

            var best = byDay.OrderByDescending(d => d.Value).Select(d => (DateOnly?)d.Key).FirstOrDefault();
            // المتوسط على أيام الشغل بس (من غير الجمعة والإجازات واللي لسه ما جاش)
            var openDays = lastDay < from ? 0 : calendar.OpenDays(from, lastDay);

            var byMethod = records
                .GroupBy(r => r.Method)
                .Select(g => new
                {
                    Method = g.Key == "Card" ? "كارت" : "يدوي",
                    Amount = g.Count(),
                    Percent = records.Count > 0 ? Math.Round((decimal)g.Count() / records.Count * 100) : 0
                })
                .ToList();

            return Ok(new
            {
                TotalAttendance = records.Count,
                OpenDays = openDays,
                DailyAverage = openDays > 0 ? Math.Round((decimal)records.Count / openDays, 1) : 0,
                BestDay = best == null ? null : new
                {
                    Label = $"{DayNames[(int)best.Value.DayOfWeek]} {best.Value.Day}/{best.Value.Month}",
                    Amount = byDay[best.Value]
                },
                Points = points,
                ByMethod = byMethod
            });
        }

        [HttpGet("subscriptions")]
        public async Task<IActionResult> GetSubscriptionsReport([FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            if (to < from) return BadRequest(new { message = "تاريخ النهاية قبل البداية" });

            var subs = await _context.Subscriptions.AsNoTracking()
                .Where(s => s.StartDate >= from && s.StartDate <= to)
                .Select(s => new { s.Id, s.TraineeId, PlanName = s.Plan.Name, s.StartDate, s.Price })
                .ToListAsync();

            var traineeIds = subs.Select(s => s.TraineeId).Distinct().ToList();

            // أول اشتراك لكل متدرب (بأقل Id — نفس منطق تقرير الإيرادات) عشان نفرّق الجديد من التجديد
            var firstSubId = await _context.Subscriptions.AsNoTracking()
                .Where(s => traineeIds.Contains(s.TraineeId))
                .GroupBy(s => s.TraineeId)
                .Select(g => new { TraineeId = g.Key, FirstId = g.Min(x => x.Id) })
                .ToDictionaryAsync(x => x.TraineeId, x => x.FirstId);

            bool IsNew(int traineeId, int subId) => firstSubId.TryGetValue(traineeId, out var f) && f == subId;

            var byDate = subs.GroupBy(s => s.StartDate).ToDictionary(g => g.Key, g => g.Count());
            var points = byDate.Keys.OrderBy(d => d)
                .Select(d => new
                {
                    Label = $"{DayNames[(int)d.DayOfWeek]} {d.Day}/{d.Month}",
                    Date = d,
                    Amount = byDate[d]
                })
                .ToList();

            // الاشتراكات اللي خلصت في الفترة (حسب الباقة)
            var expired = await _context.Subscriptions.AsNoTracking()
                .Where(s => s.EndDate >= from && s.EndDate <= to)
                .Select(s => new { PlanName = s.Plan.Name })
                .ToListAsync();
            var expiredByPlan = expired.GroupBy(e => e.PlanName).ToDictionary(g => g.Key, g => g.Count());

            var planNames = subs.Select(s => s.PlanName).Union(expiredByPlan.Keys).Distinct();
            var byPlan = planNames
                .Select(name =>
                {
                    var list = subs.Where(s => s.PlanName == name).ToList();
                    return new
                    {
                        PlanName = name,
                        NewCount = list.Count(s => IsNew(s.TraineeId, s.Id)),
                        RenewedCount = list.Count(s => !IsNew(s.TraineeId, s.Id)),
                        ExpiredCount = expiredByPlan.GetValueOrDefault(name),
                        Revenue = list.Sum(s => s.Price)
                    };
                })
                .OrderByDescending(x => x.Revenue)
                .ToList();

            return Ok(new
            {
                NewCount = subs.Count(s => IsNew(s.TraineeId, s.Id)),
                RenewedCount = subs.Count(s => !IsNew(s.TraineeId, s.Id)),
                ExpiredCount = expired.Count,
                TotalValue = subs.Sum(s => s.Price),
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
            if (to < from) return BadRequest(new { message = "تاريخ النهاية قبل البداية" });

            // الأيام اللي لسه ما جاتش مش غياب
            var today = AppClock.TodayDate;
            if (to > today) to = today;
            if (to < from) return Ok(new List<AbsenceRowDto>());

            var subs = await _context.Subscriptions.AsNoTracking()
                .Where(s => s.Trainee.IsActive && s.StartDate <= to && s.EndDate >= from)
                .Select(s => new
                {
                    s.TraineeId,
                    s.StartDate,
                    s.EndDate,
                    Freezes = s.Freezes
                        .Where(f => f.Days > 0 && f.StartDate <= to && f.EndDate >= from)
                        .Select(f => new { f.StartDate, f.EndDate })
                        .ToList()
                })
                .ToListAsync();

            var traineeIds = subs.Select(s => s.TraineeId).Distinct().ToList();
            var rangeStart = from.ToDateTime(TimeOnly.MinValue);
            var rangeEnd = to.ToDateTime(TimeOnly.MinValue).AddDays(1);

            var attendanceTimes = await _context.Attendance.AsNoTracking()
                .Where(a => traineeIds.Contains(a.TraineeId) && a.CheckInTime >= rangeStart && a.CheckInTime < rangeEnd)
                .Select(a => new { a.TraineeId, a.CheckInTime })
                .ToListAsync();
            var attendanceSet = attendanceTimes
                .Select(a => (a.TraineeId, DateOnly.FromDateTime(a.CheckInTime)))
                .ToHashSet();

            var lastAttendance = await _context.Attendance.AsNoTracking()
                .Where(a => traineeIds.Contains(a.TraineeId))
                .GroupBy(a => a.TraineeId)
                .Select(g => new { TraineeId = g.Key, Last = g.Max(x => x.CheckInTime) })
                .ToDictionaryAsync(x => x.TraineeId, x => x.Last);

            var traineesDict = await _context.Trainees.AsNoTracking()
                .Where(t => traineeIds.Contains(t.Id))
                .Select(t => new { t.Id, t.FirstName, t.LastName, t.Phone, ParentPhone = t.Parent != null ? t.Parent.Phone : null })
                .ToDictionaryAsync(t => t.Id);

            // الإجازة الأسبوعية (الجمعة) والإجازات الرسمية من الإعدادات
            var calendar = await GymCalendar.LoadAsync(_context);

            var result = new List<AbsenceRowDto>();
            foreach (var group in subs.GroupBy(s => s.TraineeId))
            {
                // نفس اليوم ممكن يتغطى باشتراكين (تجديد بدري) — نعدّه مرة واحدة
                var counted = new HashSet<DateOnly>();
                foreach (var sub in group)
                {
                    var start = sub.StartDate < from ? from : sub.StartDate;
                    var end = sub.EndDate > to ? to : sub.EndDate;
                    for (var d = start; d <= end; d = d.AddDays(1))
                    {
                        if (calendar.IsClosed(d)) continue;                                   // إجازة الجيم
                        if (sub.Freezes.Any(f => d >= f.StartDate && d <= f.EndDate)) continue; // اشتراك متجمد
                        if (!attendanceSet.Contains((group.Key, d))) counted.Add(d);
                    }
                }

                if (counted.Count == 0 || !traineesDict.TryGetValue(group.Key, out var t)) continue;

                result.Add(new AbsenceRowDto
                {
                    TraineeId = group.Key,
                    TraineeName = $"{t.FirstName} {t.LastName}",
                    Phone = string.IsNullOrWhiteSpace(t.Phone) ? t.ParentPhone : t.Phone,
                    AbsentDays = counted.Count,
                    LastAttendance = lastAttendance.TryGetValue(group.Key, out var l) ? l : null
                });
            }

            return Ok(result.OrderByDescending(r => r.AbsentDays).ThenBy(r => r.TraineeName).Take(100));
        }

        // ===================== التصدير =====================

        public class ExportSheetDto
        {
            public string Name { get; set; } = "تقرير";
            public List<string> Columns { get; set; } = new();
            public List<List<JsonElement>> Rows { get; set; } = new();
        }

        public class ExportRequestDto
        {
            public string Title { get; set; } = "تقرير";
            public string? Subtitle { get; set; }
            public List<ExportSheetDto> Sheets { get; set; } = new();
        }

        // POST api/Reports/export — بياخد جداول التقرير الظاهر ويرجّعها ملف Excel (عربي من اليمين للشمال)
        [HttpPost("export")]
        public IActionResult Export([FromBody] ExportRequestDto dto)
        {
            if (dto.Sheets == null || dto.Sheets.Count == 0 || dto.Sheets.All(s => s.Rows.Count == 0 && s.Columns.Count == 0))
                return BadRequest(new { message = "مفيش بيانات للتصدير" });

            using var wb = new XLWorkbook();
            wb.RightToLeft = true;
            var usedNames = new HashSet<string>();

            foreach (var sheet in dto.Sheets.Take(20))
            {
                var ws = wb.Worksheets.Add(SafeSheetName(sheet.Name, usedNames));
                ws.RightToLeft = true;

                var row = 1;
                ws.Cell(row, 1).Value = dto.Title;
                ws.Cell(row, 1).Style.Font.Bold = true;
                ws.Cell(row, 1).Style.Font.FontSize = 14;
                row++;
                if (!string.IsNullOrWhiteSpace(dto.Subtitle))
                {
                    ws.Cell(row, 1).Value = dto.Subtitle;
                    ws.Cell(row, 1).Style.Font.FontColor = XLColor.Gray;
                    row++;
                }
                row++;

                var headerRow = row;
                for (var c = 0; c < sheet.Columns.Count; c++)
                    ws.Cell(row, c + 1).Value = sheet.Columns[c];
                if (sheet.Columns.Count > 0)
                {
                    var header = ws.Range(row, 1, row, sheet.Columns.Count);
                    header.Style.Font.Bold = true;
                    header.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF0FF");
                    header.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                    row++;
                }

                foreach (var r in sheet.Rows.Take(20000))
                {
                    for (var c = 0; c < r.Count; c++)
                    {
                        var cell = ws.Cell(row, c + 1);
                        var v = r[c];
                        switch (v.ValueKind)
                        {
                            case JsonValueKind.Number:
                                cell.Value = v.GetDouble();
                                cell.Style.NumberFormat.Format = "#,##0.##";
                                break;
                            case JsonValueKind.String:
                                cell.Value = v.GetString() ?? "";
                                break;
                            case JsonValueKind.True:
                                cell.Value = "نعم";
                                break;
                            case JsonValueKind.False:
                                cell.Value = "لا";
                                break;
                            default:
                                cell.Value = "";
                                break;
                        }
                    }
                    row++;
                }

                if (sheet.Columns.Count > 0 && row - 1 > headerRow)
                    ws.Range(headerRow, 1, row - 1, sheet.Columns.Count).SetAutoFilter();
                ws.Columns().AdjustToContents(8.0, 60.0);
            }

            using var stream = new MemoryStream();
            wb.SaveAs(stream);
            var fileName = $"{SafeFileName(dto.Title)}-{AppClock.Now:yyyy-MM-dd}.xlsx";
            return File(stream.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }

        // أسماء الشيتات في Excel: 31 حرف بالكتير ومن غير \ / ? * [ ] : ومش مكررة
        private static string SafeSheetName(string? name, HashSet<string> used)
        {
            var invalid = new[] { '\\', '/', '?', '*', '[', ']', ':' };
            var clean = new string((name ?? "").Where(ch => !invalid.Contains(ch)).ToArray()).Trim();
            if (string.IsNullOrWhiteSpace(clean)) clean = "تقرير";
            if (clean.Length > 28) clean = clean[..28];
            var candidate = clean;
            var i = 2;
            while (!used.Add(candidate)) candidate = $"{clean} {i++}";
            return candidate;
        }

        private static string SafeFileName(string? name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var clean = new string((name ?? "report").Where(ch => !invalid.Contains(ch)).ToArray()).Trim();
            return string.IsNullOrWhiteSpace(clean) ? "report" : clean;
        }
    }
}
