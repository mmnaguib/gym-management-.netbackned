namespace gym.Data.Models
{
    // مصروفات الجيم (إيجار، مرتبات، كهربا، صيانة ...) — بتتخصم من الإيراد عشان صافي الربح
    public class Expense
    {
        public int Id { get; set; }
        public DateOnly Date { get; set; }
        public string Category { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string? Notes { get; set; }
        public string StaffName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = AppClock.Now;
        public int? MaintenanceLogId { get; set; }
    }
}
