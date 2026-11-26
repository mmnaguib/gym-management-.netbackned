namespace gym.Data.Models
{
    /// <summary>
    /// تجميد اشتراك: الأيام دي مش بتتحسب من الاشتراك، فتاريخ النهاية بيتمد بنفس عددها.
    /// أثناء التجميد العضو مش بيقدر يسجل حضور.
    /// الحد الأقصى لكل اشتراك = Plan.FreezeDaysAllowed (المدير يقدر يتخطاه).
    /// </summary>
    public class SubscriptionFreeze
    {
        public int Id { get; set; }
        public int SubscriptionId { get; set; }
        public Subscription Subscription { get; set; } = null!;

        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }      // آخر يوم تجميد (شامل)
        public int Days { get; set; }              // الأيام اللي اتحسبت فعلًا (بتقل لو التجميد اتنهى بدري)

        public string Reason { get; set; } = string.Empty;
        public string StaffName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = AppClock.Now;

        public DateTime? EndedEarlyAt { get; set; }
        public string? EndedEarlyBy { get; set; }
    }

    /// <summary>متابعة عضو (رسالة واتساب / مكالمة) — عشان محدش يكلّمه مرتين في نفس اليوم.</summary>
    public class MemberFollowUp
    {
        public int Id { get; set; }
        public int TraineeId { get; set; }
        public Trainee Trainee { get; set; } = null!;
        public DateTime Date { get; set; } = AppClock.Now;
        public string Reason { get; set; } = FollowUpReasons.Absent;   // Absent / Renewal / Arrears
        public string Channel { get; set; } = FollowUpChannels.WhatsApp; // WhatsApp / Call
        public string? Note { get; set; }
        public string StaffName { get; set; } = string.Empty;
    }

    public static class FollowUpReasons
    {
        public const string Absent = "Absent";
        public const string Renewal = "Renewal";
        public const string Arrears = "Arrears";
        public static readonly string[] All = { Absent, Renewal, Arrears };
    }

    public static class FollowUpChannels
    {
        public const string WhatsApp = "WhatsApp";
        public const string Call = "Call";
        public static readonly string[] All = { WhatsApp, Call };
    }
}
