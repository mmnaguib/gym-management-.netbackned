using gym.Data.Dtos;

namespace gym.Data.Models
{
    public class Subscription
    {
        public int Id { get; set; }
        public int TraineeId { get; set; }
        public int PlanId { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }
        public int? TotalSessions { get; set; }
        public decimal Price { get; set; }
        public Trainee Trainee { get; set; } = null!;
        public Plan Plan { get; set; } = null!;
        public int? RemainingSessions { get; set; }

        // العرض اللي اتطبق وقت الاشتراك (لو فيه) وقيمة الخصم من سعر الباقة
        public int? OfferId { get; set; }
        public PlanOffer? Offer { get; set; }
        public decimal DiscountAmount { get; set; }
        public ICollection<Attendance> Attendance { get; set; } = new List<Attendance>();
        public ICollection<Payment> Payments { get; set; } = new List<Payment>();
        public ICollection<SubscriptionFreeze> Freezes { get; set; } = new List<SubscriptionFreeze>();

    }
}
