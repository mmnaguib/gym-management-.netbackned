namespace gym.Data.Models
{
    public class Plan
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int DurationInMonths { get; set; }
        public decimal Price { get; set; }
        public string? Description { get; set; }
        public int? SessionsPerWeek { get; set; }   // للعرض فقط
        public int? TotalSessions { get; set; }     // null = غير محدود
        public int FreezeDaysAllowed { get; set; }  // اختياري
        public bool IsActive { get; set; } = true;
        public ICollection<Subscription> Subscriptions { get; set; } = new List<Subscription>();
    }
}
