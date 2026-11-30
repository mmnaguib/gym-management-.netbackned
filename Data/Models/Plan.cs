namespace gym.Data.Models
{
    public static class PlanDurationUnits
    {
        public const string Day = "Day";
        public const string Week = "Week";
        public const string Month = "Month";

        public static readonly string[] All = { Day, Week, Month };
    }

    public class Plan
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        // مدة الباقة = DurationInMonths × DurationUnit
        // (الاسم القديم اتساب زي ما هو عشان الداتا الموجودة — الرقم دلوقتي عدد "وحدات" المدة)
        public int DurationInMonths { get; set; }
        public string DurationUnit { get; set; } = PlanDurationUnits.Month; // Day / Week / Month

        public decimal Price { get; set; }
        public string? Description { get; set; }
        public int? SessionsPerWeek { get; set; }   // للعرض فقط
        public int? TotalSessions { get; set; }     // null = غير محدود (1 = حصة واحدة)
        public int FreezeDaysAllowed { get; set; }  // اختياري
        public bool IsActive { get; set; } = true;
        public ICollection<Subscription> Subscriptions { get; set; } = new List<Subscription>();

        public int DurationValue => DurationInMonths > 0 ? DurationInMonths : 1;

        /// <summary>
        /// تاريخ نهاية اشتراك بيبدأ في start.
        /// بالأيام/الأسابيع النهاية شاملة (حصة يوم واحد تنتهي في نفس اليوم)،
        /// وبالشهور زي ما كانت (نفس اليوم في الشهر اللي بعده) عشان الاشتراكات القديمة.
        /// </summary>
        public DateOnly EndDateFrom(DateOnly start) => DurationUnit switch
        {
            PlanDurationUnits.Day => start.AddDays(DurationValue - 1),
            PlanDurationUnits.Week => start.AddDays(DurationValue * 7 - 1),
            _ => start.AddMonths(DurationValue),
        };

        /// <summary>عدد الأسابيع التقريبي (لحساب إجمالي الحصص من الحصص الأسبوعية)</summary>
        public int ApproxWeeks => DurationUnit switch
        {
            PlanDurationUnits.Day => Math.Max(1, (int)Math.Ceiling(DurationValue / 7.0)),
            PlanDurationUnits.Week => DurationValue,
            _ => DurationValue * 4,
        };

        /// <summary>المدة بالأيام التقريبية (للترتيب والمقارنة)</summary>
        public int ApproxDays => DurationUnit switch
        {
            PlanDurationUnits.Day => DurationValue,
            PlanDurationUnits.Week => DurationValue * 7,
            _ => DurationValue * 30,
        };

        public bool IsSingleSession => TotalSessions == 1;
    }
}
