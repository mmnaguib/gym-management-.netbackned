namespace gym.Data.Models
{
    public class SalaryPayment
    {
        public int Id { get; set; }

        public int EmployeeId { get; set; }

        public DateOnly Month { get; set; }

        public decimal BasicSalary { get; set; }

        public decimal TotalBonuses { get; set; }

        public decimal TotalDeductions { get; set; }

        public decimal NetSalary { get; set; }

        public DateOnly PaymentDate { get; set; }

        public string Status { get; set; }
    }
}
