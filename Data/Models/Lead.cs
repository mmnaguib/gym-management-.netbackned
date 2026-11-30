namespace gym.Data.Models
{
    public static class LeadStatuses
    {
        public const string New = "New";               // جديد
        public const string Contacted = "Contacted";   // اتكلمنا معاه
        public const string Interested = "Interested"; // مهتم
        public const string Trial = "Trial";           // حجز/حضر حصة تجريبية
        public const string Converted = "Converted";   // اشترك (بقى عميل)
        public const string Lost = "Lost";             // مش مهتم

        public static readonly string[] All = { New, Contacted, Interested, Trial, Converted, Lost };
    }

    public static class LeadSources
    {
        public static readonly string[] All =
            { "WalkIn", "Phone", "WhatsApp", "Facebook", "Instagram", "Website", "Referral", "Other" };
    }

    /// <summary>عميل محتمل: سأل عن الجيم ولسه ما اشتركش — بنتابعه لحد ما يشترك أو نقفل معاه</summary>
    public class Lead
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public byte? Gender { get; set; }
        public string Source { get; set; } = "WalkIn";
        public string Status { get; set; } = LeadStatuses.New;
        public int? InterestedPlanId { get; set; }
        public Plan? InterestedPlan { get; set; }
        public string? Notes { get; set; }
        public DateOnly? NextFollowUp { get; set; }
        public string? LostReason { get; set; }
        public int? ConvertedTraineeId { get; set; }
        public DateTime CreatedAt { get; set; } = AppClock.Now;
        public DateTime? LastContactAt { get; set; }
        public string StaffName { get; set; } = string.Empty;   // اللي سجله (أو "الموقع")
        public List<LeadActivity> Activities { get; set; } = new();
    }

    /// <summary>متابعة مع عميل محتمل (مكالمة / واتساب / زيارة / ملاحظة / تغيير حالة)</summary>
    public class LeadActivity
    {
        public int Id { get; set; }
        public int LeadId { get; set; }
        public Lead Lead { get; set; } = null!;
        public DateTime Date { get; set; } = AppClock.Now;
        public string Type { get; set; } = "Note";
        public string? Note { get; set; }
        public string StaffName { get; set; } = string.Empty;
    }
}
