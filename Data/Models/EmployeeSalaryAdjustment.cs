namespace gym.Data.Models
{
    public enum EmployeeSalaryAdjustmenType
    {
        Bouns = 1,
        Discount = 2,
    }
    public class EmployeeSalaryAdjustment
    {
        public int Id { get; set; }
        public int EmployeeId { get; set; }
        public EmployeeSalaryAdjustmenType Type { get; set; }
        public decimal Amount { get; set; }
        public string Reason { get; set; } = string.Empty;
        public DateOnly Month { get; set; }
        public DateTime CreatedAt { get; set; }

        public string Status { get; set; } = "Pending";
    }
}
