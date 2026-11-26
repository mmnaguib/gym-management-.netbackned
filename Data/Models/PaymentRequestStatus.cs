namespace gym.Data.Models
{
    public enum PaymentRequestStatus { Pending, Approved, Rejected }
    public class PaymentRequest
    {
        public int Id { get; set; }
        public int TraineeId { get; set; }
        public int SubscriptionId { get; set; }
        public decimal Amount { get; set; }
        public string PaymentMethod { get; set; } = "";
        public string? Notes { get; set; }
        public PaymentRequestStatus Status { get; set; } = PaymentRequestStatus.Pending;
        public DateTime CreatedAt { get; set; } = AppClock.Now;
        public Trainee Trainee { get; set; } = null!;
        public Subscription Subscription { get; set; } = null!;

    }
}
