using gym.Data.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace gym.Data
{
    // إعدادات الورديات (متخزنة في جدول Settings كـ key/value — مش محتاجة migration)
    public static class ShiftSettingKeys
    {
        public const string RequireOpen = "ShiftRequireOpen";        // true/false
        public const string AutoCloseMode = "ShiftAutoCloseMode";    // off / hours / time
        public const string AutoCloseHours = "ShiftAutoCloseHours";  // مثلًا 12
        public const string AutoCloseTime = "ShiftAutoCloseTime";    // HH:mm مثلًا 03:00

        public static readonly string[] All = { RequireOpen, AutoCloseMode, AutoCloseHours, AutoCloseTime };
    }

    public class ShiftSettings
    {
        public const string ModeOff = "off";
        public const string ModeHours = "hours";
        public const string ModeTime = "time";

        public bool RequireOpen { get; set; } = true;
        public string AutoCloseMode { get; set; } = ModeHours;
        public int AutoCloseHours { get; set; } = 12;
        public TimeOnly AutoCloseTime { get; set; } = new(3, 0);

        public static async Task<ShiftSettings> LoadAsync(AppDbContext ctx)
        {
            var raw = await ctx.Settings.AsNoTracking()
                .Where(s => ShiftSettingKeys.All.Contains(s.Key))
                .ToDictionaryAsync(s => s.Key, s => s.Value);

            var result = new ShiftSettings();
            if (raw.TryGetValue(ShiftSettingKeys.RequireOpen, out var req) && bool.TryParse(req, out var r))
                result.RequireOpen = r;
            if (raw.TryGetValue(ShiftSettingKeys.AutoCloseMode, out var mode) &&
                (mode == ModeOff || mode == ModeHours || mode == ModeTime))
                result.AutoCloseMode = mode;
            if (raw.TryGetValue(ShiftSettingKeys.AutoCloseHours, out var h) && int.TryParse(h, out var hours) && hours is >= 1 and <= 48)
                result.AutoCloseHours = hours;
            if (raw.TryGetValue(ShiftSettingKeys.AutoCloseTime, out var t) && TimeOnly.TryParse(t, out var time))
                result.AutoCloseTime = time;
            return result;
        }

        /// <summary>
        /// إمتى الوردية دي المفروض تتقفل تلقائي (null لو القفل التلقائي مقفول).
        ///  - hours: بعد N ساعة من الفتح
        ///  - time:  أول مرة الساعة تيجي على الوقت المحدد بعد الفتح (ولو أقل من ساعة نأجلها لليوم اللي بعده)
        /// </summary>
        public DateTime? CutoffFor(DateTime openedAt)
        {
            if (AutoCloseMode == ModeHours) return openedAt.AddHours(AutoCloseHours);
            if (AutoCloseMode == ModeTime)
            {
                var cutoff = openedAt.Date + AutoCloseTime.ToTimeSpan();
                if (cutoff < openedAt.AddHours(1)) cutoff = cutoff.AddDays(1);
                return cutoff;
            }
            return null;
        }
    }

    public static class ShiftQueries
    {
        public const string AutoClosedBy = "إقفال تلقائي";

        /// <summary>
        /// يقفل الورديات اللي عدّت وقتها. الكاش ما اتعدّش، فـ CountedCash و Difference بيفضلوا null
        /// لحد ما حد يكتب العدّ (أو الوردية اللي بعدها تتفتح ويتحسب رصيد بدايتها كعدّ ليها).
        /// userId: لو موجود يقفل وردية الموظف ده بس (فحص سريع قبل أي عملية).
        /// </summary>
        public static async Task<int> AutoCloseOverdueAsync(AppDbContext ctx, string? userId = null)
        {
            var settings = await ShiftSettings.LoadAsync(ctx);
            if (settings.AutoCloseMode == ShiftSettings.ModeOff) return 0;

            var q = ctx.CashShifts.Where(s => s.ClosedAt == null);
            if (userId != null) q = q.Where(s => s.StaffUserId == userId);
            var open = await q.ToListAsync();

            var now = AppClock.Now;
            var closed = new List<CashShift>();
            foreach (var shift in open)
            {
                var cutoff = settings.CutoffFor(shift.OpenedAt);
                if (cutoff == null || now < cutoff) continue;

                var summary = await SummarizeAsync(ctx, shift);
                shift.ClosedAt = cutoff;
                shift.ClosedByName = AutoClosedBy;
                shift.ExpectedCash = summary.ExpectedCash;
                shift.CountedCash = null;
                shift.Difference = null;
                shift.CloseNotes = "اتقفلت تلقائي — الكاش ما اتعدّش";
                closed.Add(shift);
            }

            if (closed.Count == 0) return 0;
            await ctx.SaveChangesAsync();
            foreach (var s in closed)
                await AuditLogger.Log(ctx, AutoClosedBy, "إقفال وردية تلقائي",
                    $"وردية #{s.Id} ({s.StaffName}) — المتوقع في الدرج {s.ExpectedCash} ج.م — لم يتم العدّ");
            return closed.Count;
        }

        public static string UserId(ClaimsPrincipal user) =>
            user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? "";

        public static string StaffName(ClaimsPrincipal user) =>
            user.StaffName();

        /// <summary>الوردية المفتوحة للموظف الحالي (null لو مفيش) — بتتربط بيها أي دفعة/بيعة/مرتجع.</summary>
        public static async Task<int?> OpenShiftIdAsync(AppDbContext ctx, ClaimsPrincipal user)
        {
            var uid = UserId(user);
            if (uid.Length == 0) return null;
            // لو ورديته عدّت وقت القفل التلقائي تتقفل الأول، فالعملية متتحسبش عليها
            await AutoCloseOverdueAsync(ctx, uid);
            return await ctx.CashShifts
                .Where(s => s.StaffUserId == uid && s.ClosedAt == null)
                .Select(s => (int?)s.Id)
                .FirstOrDefaultAsync();
        }

        public const string NoOpenShiftCode = "NO_OPEN_SHIFT";

        /// <summary>
        /// لأي عملية فيها فلوس: يرجّع وردية الموظف المفتوحة.
        /// لو مفيش وردية والإعداد "لازم وردية مفتوحة" شغال → 409 بكود NO_OPEN_SHIFT
        /// (الواجهة بتفتح شباك "افتح ورديتك" لما تشوفه).
        /// </summary>
        public static async Task<(int? ShiftId, IActionResult? Error)> ResolveForMoneyAsync(AppDbContext ctx, ClaimsPrincipal user)
        {
            var id = await OpenShiftIdAsync(ctx, user);
            if (id != null) return (id, null);

            var settings = await ShiftSettings.LoadAsync(ctx);
            if (!settings.RequireOpen) return (null, null);

            return (null, new ConflictObjectResult(new
            {
                code = NoOpenShiftCode,
                message = "لازم تفتح وردية الأول قبل ما تسجل أي فلوس"
            }));
        }

        public class MethodLine
        {
            public string Method { get; set; } = "";
            public string Label { get; set; } = "";
            public decimal Payments { get; set; }
            public decimal Sales { get; set; }
            public decimal Refunds { get; set; }
            public decimal Net => Payments + Sales - Refunds;
        }

        public class ShiftSummary
        {
            public decimal OpeningCash { get; set; }
            public List<MethodLine> ByMethod { get; set; } = new();
            public decimal CashIn { get; set; }       // حركات إيداع يدوية
            public decimal CashOut { get; set; }      // سحب / تسليم
            public decimal Expenses { get; set; }     // مصروفات اتصرفت كاش من الدرج
            public int ExpensesCount { get; set; }
            public int PaymentsCount { get; set; }
            public int SalesCount { get; set; }
            public int RefundsCount { get; set; }
            public decimal TotalRevenue { get; set; } // كل الطرق، بعد المرتجعات
            public decimal ExpectedCash { get; set; } // المفروض يكون في الدرج
        }

        private static string Norm(string? m) => string.IsNullOrWhiteSpace(m) ? "Cash" : m;

        /// <summary>
        /// الكاش المتوقع = رصيد البداية + (دفعات كاش + مبيعات كاش − مرتجعات كاش) + إيداعات − سحوبات − مصروفات من الدرج
        /// </summary>
        public static async Task<ShiftSummary> SummarizeAsync(AppDbContext ctx, CashShift shift)
        {
            var payments = await ctx.Payments.AsNoTracking()
                .Where(p => p.CashShiftId == shift.Id)
                .Select(p => new { p.PaymentMethod, p.Amount })
                .ToListAsync();
            var sales = await ctx.ProductSales.AsNoTracking()
                .Where(s => s.CashShiftId == shift.Id)
                .Select(s => new { s.PaymentMethod, s.TotalAmount })
                .ToListAsync();
            var refunds = await ctx.Refunds.AsNoTracking()
                .Where(r => r.CashShiftId == shift.Id)
                .Select(r => new { r.PaymentMethod, r.Amount })
                .ToListAsync();
            var movements = await ctx.CashMovements.AsNoTracking()
                .Where(m => m.CashShiftId == shift.Id)
                .Select(m => new { m.Type, m.Amount })
                .ToListAsync();
            // المصروفات الكاش اللي اتصرفت من درج الوردية دي
            var expenses = await ctx.Expenses.AsNoTracking()
                .Where(e => e.CashShiftId == shift.Id)
                .Select(e => e.Amount)
                .ToListAsync();

            var methods = payments.Select(p => Norm(p.PaymentMethod))
                .Concat(sales.Select(s => Norm(s.PaymentMethod)))
                .Concat(refunds.Select(r => Norm(r.PaymentMethod)))
                .Append("Cash")
                .Distinct()
                .OrderBy(m => m == "Cash" ? 0 : 1).ThenBy(m => m)
                .ToList();

            var byMethod = methods.Select(m => new MethodLine
            {
                Method = m,
                Label = RevenueQueries.MethodLabel(m),
                Payments = payments.Where(p => Norm(p.PaymentMethod) == m).Sum(p => p.Amount),
                Sales = sales.Where(s => Norm(s.PaymentMethod) == m).Sum(s => s.TotalAmount),
                Refunds = refunds.Where(r => Norm(r.PaymentMethod) == m).Sum(r => r.Amount),
            }).ToList();

            var cashIn = movements.Where(m => m.Type == CashMovementTypes.In).Sum(m => m.Amount);
            var cashOut = movements.Where(m => m.Type == CashMovementTypes.Out).Sum(m => m.Amount);
            var cashNet = byMethod.First(x => x.Method == "Cash").Net;

            return new ShiftSummary
            {
                OpeningCash = shift.OpeningCash,
                ByMethod = byMethod,
                CashIn = cashIn,
                CashOut = cashOut,
                Expenses = expenses.Sum(),
                ExpensesCount = expenses.Count,
                PaymentsCount = payments.Count,
                SalesCount = sales.Count,
                RefundsCount = refunds.Count,
                TotalRevenue = byMethod.Sum(x => x.Net),
                ExpectedCash = shift.OpeningCash + cashNet + cashIn - cashOut - expenses.Sum(),
            };
        }
    }
}
