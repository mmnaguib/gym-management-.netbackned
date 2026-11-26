namespace gym.Data.Models
{
    public class AuditLog
    {
        public int Id { get; set; }
        public string StaffName { get; set; } = "";
        public string Action { get; set; } = "";
        public string? Details { get; set; }
        public DateTime Time { get; set; }
    }
}
