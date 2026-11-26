using gym.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace gym.Data
{
    /// <summary>
    /// مصادر الإيراد في الجيم.
    ///  - NewSubscription: دفعة على أول اشتراك للمتدرب
    ///  - Renewal:         دفعة على اشتراك قبله اشتراك تاني لنفس المتدرب (تجديد)
    ///  - Product:         بيع منتجات (مكملات، مياه، إكسسوارات...)
    /// التصنيف بيتحسب من البيانات نفسها، فبيشتغل على الداتا القديمة كمان من غير migration.
    /// </summary>
    public static class RevenueSources
    {
        public const string NewSubscription = "NewSubscription";
        public const string Renewal = "Renewal";
        public const string Product = "Product";

        public static readonly string[] All = { NewSubscription, Renewal, Product };

        public static readonly Dictionary<string, string> Labels = new()
        {
            [NewSubscription] = "اشتراكات جديدة",
            [Renewal] = "تجديدات",
            [Product] = "مبيعات المنتجات",
        };

        public static bool IsValid(string? source) => source != null && All.Contains(source);
    }

    public class RevenueEntry
    {
        public string Source { get; set; } = "";
        public int RefId { get; set; }                 // PaymentId أو ProductSaleId
        public DateTime Date { get; set; }
        public decimal Amount { get; set; }
        public string? PaymentMethod { get; set; }
        public string StaffName { get; set; } = "";
        public int? TraineeId { get; set; }
        public string? TraineeName { get; set; }
        public string Description { get; set; } = ""; // اسم الباقة أو ملخص المنتجات
        public string? Notes { get; set; }
        public int? SubscriptionId { get; set; }
        // للمنتجات: تكلفة البضاعة المباعة (عشان الربح الإجمالي) — سالبة في المرتجعات
        public decimal? Cost { get; set; }

        // المرتجعات: سطر بمبلغ سالب تحت نفس مصدر العملية الأصلية
        public bool IsRefund { get; set; }
        public int? OriginalRefId { get; set; }        // الدفعة/البيعة اللي اترجعت
        public decimal RefundedAmount { get; set; }    // للعمليات الأصلية: كام اترجع منها لحد دلوقتي
        public int? CashShiftId { get; set; }
    }

    public static class RevenueQueries
    {
        /// <summary>
        /// كل حركات الإيراد في الفترة [start, end) من الدفعات ومبيعات المنتجات، مصنفة حسب المصدر.
        /// </summary>
        public static async Task<List<RevenueEntry>> GetEntriesAsync(
            AppDbContext ctx, DateTime start, DateTime end, string? source = null)
        {
            var result = new List<RevenueEntry>();

            if (source == null || source != RevenueSources.Product)
            {
                var payments = await ctx.Payments
                    .AsNoTracking()
                    .Where(p => p.Date >= start && p.Date < end)
                    .Select(p => new
                    {
                        p.Id,
                        p.Date,
                        p.Amount,
                        p.RefundedAmount,
                        p.CashShiftId,
                        p.PaymentMethod,
                        p.StaffName,
                        p.Notes,
                        p.TraineeId,
                        TraineeName = p.Trainee.FirstName + " " + p.Trainee.LastName,
                        p.SubscriptionId,
                        PlanName = p.Subscription.Plan.Name,
                        // تجديد = المتدرب عنده اشتراك أقدم من الاشتراك ده
                        IsRenewal = ctx.Subscriptions.Any(o =>
                            o.TraineeId == p.Subscription.TraineeId && o.Id < p.SubscriptionId)
                    })
                    .ToListAsync();

                result.AddRange(payments
                    .Select(p => new RevenueEntry
                    {
                        Source = p.IsRenewal ? RevenueSources.Renewal : RevenueSources.NewSubscription,
                        RefId = p.Id,
                        Date = p.Date,
                        Amount = p.Amount,
                        PaymentMethod = p.PaymentMethod,
                        StaffName = p.StaffName,
                        TraineeId = p.TraineeId,
                        TraineeName = p.TraineeName,
                        Description = p.PlanName,
                        Notes = p.Notes,
                        SubscriptionId = p.SubscriptionId,
                        RefundedAmount = p.RefundedAmount,
                        CashShiftId = p.CashShiftId,
                    })
                    .Where(e => source == null || e.Source == source));
            }

            if (source == null || source == RevenueSources.Product)
            {
                var sales = await ctx.ProductSales
                    .AsNoTracking()
                    .Where(s => s.Date >= start && s.Date < end)
                    .Select(s => new
                    {
                        s.Id,
                        s.Date,
                        s.TotalAmount,
                        s.PaymentMethod,
                        s.StaffName,
                        s.Notes,
                        s.CashShiftId,
                        Items = s.Items.Select(i => new
                        {
                            i.Product.Name,
                            i.Quantity,
                            i.RefundedQuantity,
                            i.UnitPriceAtSale,
                            // بيعات قديمة قبل إضافة UnitCostAtSale → نستخدم سعر الشراء الحالي
                            UnitCost = i.UnitCostAtSale > 0 ? i.UnitCostAtSale : i.Product.PurchasePrice
                        })
                    })
                    .ToListAsync();

                result.AddRange(sales.Select(s => new RevenueEntry
                {
                    Source = RevenueSources.Product,
                    RefId = s.Id,
                    Date = s.Date,
                    Amount = s.TotalAmount,
                    PaymentMethod = s.PaymentMethod,
                    StaffName = s.StaffName,
                    Description = string.Join("، ", s.Items.Select(i => i.Quantity > 1 ? $"{i.Name} ×{i.Quantity}" : i.Name)),
                    Notes = s.Notes,
                    Cost = s.Items.Sum(i => i.UnitCost * i.Quantity),
                    RefundedAmount = s.Items.Sum(i => i.UnitPriceAtSale * i.RefundedQuantity),
                    CashShiftId = s.CashShiftId,
                }));
            }

            // ===== المرتجعات (بالسالب في تاريخ المرتجع) =====
            var refunds = await ctx.Refunds
                .AsNoTracking()
                .Where(r => r.Date >= start && r.Date < end)
                .Select(r => new
                {
                    r.Id,
                    r.Type,
                    r.Date,
                    r.Amount,
                    r.PaymentMethod,
                    r.StaffName,
                    r.Reason,
                    r.CashShiftId,
                    r.PaymentId,
                    r.ProductSaleId,
                    TraineeId = r.Payment != null ? (int?)r.Payment.TraineeId : null,
                    TraineeName = r.Payment != null ? r.Payment.Trainee.FirstName + " " + r.Payment.Trainee.LastName : null,
                    PlanName = r.Payment != null ? r.Payment.Subscription.Plan.Name : null,
                    SubscriptionId = r.Payment != null ? (int?)r.Payment.SubscriptionId : null,
                    IsRenewal = r.Payment != null && ctx.Subscriptions.Any(o =>
                        o.TraineeId == r.Payment.Subscription.TraineeId && o.Id < r.Payment.SubscriptionId),
                    Items = r.Items.Select(i => new { i.Product.Name, i.Quantity, i.UnitCost })
                })
                .ToListAsync();

            result.AddRange(refunds
                .Select(r => new RevenueEntry
                {
                    Source = r.Type == RefundTypes.ProductSale
                        ? RevenueSources.Product
                        : (r.IsRenewal ? RevenueSources.Renewal : RevenueSources.NewSubscription),
                    IsRefund = true,
                    RefId = r.Id,
                    OriginalRefId = r.PaymentId ?? r.ProductSaleId,
                    Date = r.Date,
                    Amount = -r.Amount,
                    PaymentMethod = r.PaymentMethod,
                    StaffName = r.StaffName,
                    TraineeId = r.TraineeId,
                    TraineeName = r.TraineeName,
                    Description = r.Type == RefundTypes.ProductSale
                        ? "مرتجع: " + string.Join("، ", r.Items.Select(i => i.Quantity > 1 ? $"{i.Name} ×{i.Quantity}" : i.Name))
                        : "مرتجع: " + r.PlanName,
                    Notes = r.Reason,
                    SubscriptionId = r.SubscriptionId,
                    Cost = r.Type == RefundTypes.ProductSale ? -r.Items.Sum(i => i.UnitCost * i.Quantity) : null,
                    CashShiftId = r.CashShiftId,
                })
                .Where(e => source == null || e.Source == source));

            return result.OrderByDescending(e => e.Date).ToList();
        }

        public class SourceTotal
        {
            public string Source { get; set; } = "";
            public string Label { get; set; } = "";
            public decimal Amount { get; set; }
            public int Count { get; set; }
            public decimal Percent { get; set; }
            public decimal Average { get; set; }
            public decimal Refunds { get; set; }      // مجموع المرتجعات (موجب) — Amount صافي بعد خصمها
            public int RefundsCount { get; set; }
        }

        /// <summary>إجمالي كل مصدر — بيرجع الـ 3 مصادر دايمًا حتى لو صفر.</summary>
        public static List<SourceTotal> TotalsBySource(IEnumerable<RevenueEntry> entries)
        {
            var list = entries.ToList();
            var total = list.Sum(e => e.Amount);
            return RevenueSources.All.Select(src =>
            {
                var all = list.Where(e => e.Source == src).ToList();
                var items = all.Where(e => !e.IsRefund).ToList();
                var refunds = all.Where(e => e.IsRefund).ToList();
                var amount = all.Sum(e => e.Amount);
                return new SourceTotal
                {
                    Source = src,
                    Label = RevenueSources.Labels[src],
                    Amount = amount,
                    Count = items.Count,
                    Percent = total > 0 ? Math.Round(amount / total * 100, 1) : 0,
                    Average = items.Count > 0 ? Math.Round(amount / items.Count, 2) : 0,
                    Refunds = -refunds.Sum(e => e.Amount),
                    RefundsCount = refunds.Count,
                };
            }).ToList();
        }

        public static string MethodLabel(string? m) => (m ?? "").ToLowerInvariant() switch
        {
            "cash" => "نقدًا",
            "visa" or "card" => "فيزا",
            "vodafonecash" => "فودافون كاش",
            "transfer" => "تحويل",
            "" => "غير محدد",
            _ => m!
        };

        public static readonly string[] AllowedMethods = { "Cash", "Visa", "VodafoneCash", "Transfer" };
    }
}
