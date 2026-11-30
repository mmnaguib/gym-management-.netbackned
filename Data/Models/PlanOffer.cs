namespace gym.Data.Models
{
    public static class OfferDiscountTypes
    {
        public const string Percent = "Percent"; // نسبة مئوية من سعر الباقة
        public const string Amount = "Amount";   // مبلغ ثابت بالجنيه

        public static readonly string[] All = { Percent, Amount };
    }

    /// <summary>
    /// عرض على باقة (أو كل الباقات لو PlanId = null) لفترة محددة — مثلاً خصم 20% لمدة 3 أيام.
    /// بيتطبق تلقائي على الاشتراك الجديد والتجديد وتغيير الباقة طول ما هو ساري.
    /// </summary>
    public class PlanOffer
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int? PlanId { get; set; }
        public Plan? Plan { get; set; }
        public string DiscountType { get; set; } = OfferDiscountTypes.Percent;
        public decimal Value { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }   // شامل
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = AppClock.Now;
        public string StaffName { get; set; } = string.Empty;

        /// <summary>قيمة الخصم على سعر معيّن (مش بتزيد عن السعر)</summary>
        public decimal DiscountFor(decimal price)
        {
            var d = DiscountType == OfferDiscountTypes.Percent
                ? Math.Round(price * Value / 100m, 2)
                : Value;
            return Math.Clamp(d, 0, price);
        }

        public bool IsRunningOn(DateOnly day) => IsActive && day >= StartDate && day <= EndDate;
    }

    public static class PlanChangeTypes
    {
        public const string Upgrade = "Upgrade";     // ترقية لباقة أغلى
        public const string Downgrade = "Downgrade"; // تخفيض لباقة أرخص
        public const string Change = "Change";       // نفس السعر
    }

    /// <summary>سجل تغيير باقة اشتراك (ترقية / تخفيض) — الاشتراك نفسه بيتعدّل والسجل ده بيفضل للتاريخ.</summary>
    public class SubscriptionPlanChange
    {
        public int Id { get; set; }
        public int SubscriptionId { get; set; }
        public Subscription Subscription { get; set; } = null!;
        public string Type { get; set; } = PlanChangeTypes.Change;
        public int OldPlanId { get; set; }
        public int NewPlanId { get; set; }
        public decimal OldPrice { get; set; }
        public decimal NewPrice { get; set; }
        public DateOnly OldEndDate { get; set; }
        public DateOnly NewEndDate { get; set; }
        public int? OldTotalSessions { get; set; }
        public int? NewTotalSessions { get; set; }
        public string? Notes { get; set; }
        public DateTime Date { get; set; } = AppClock.Now;
        public string StaffName { get; set; } = string.Empty;
    }
}
