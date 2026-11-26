using gym.Data.Models;

namespace gym.Data.Dtos
{
    public class AdjutmentDto
    {
        public int EmployeeId { get; set; }
        public EmployeeSalaryAdjustmenType Type { get; set; }
        public decimal Amount { get; set; }
        public string Reason { get; set; } = string.Empty;
        public DateOnly Month { get; set; }
    }
}
