using System.ComponentModel.DataAnnotations;

namespace gym.Data.Models
{
    public class Payment
    {
        public int Id { get; set; }
        public DateTime Date { get; set; }
        [Required]
        public int TraineeId { get; set; }
        public Trainee Trainee { get; set; }
        public string Notes { get; set; }

        public string? PaymentMethod { get; set; }

        public string StaffName { get; set; } = string.Empty;
        [Required]

        public decimal Amount { get; set; }

        public decimal RemainingBalance { get; set; }
        public int SubscriptionId { get; set; }
        public Subscription Subscription { get; set; } = null!;

        // مجموع اللي اترجع من الدفعة دي (المرتجعات). الصافي = Amount - RefundedAmount
        public decimal RefundedAmount { get; set; }

        // الوردية اللي اتسجلت فيها الدفعة (null لو الموظف ما كانش فاتح وردية)
        public int? CashShiftId { get; set; }
        public CashShift? CashShift { get; set; }

    }
}
