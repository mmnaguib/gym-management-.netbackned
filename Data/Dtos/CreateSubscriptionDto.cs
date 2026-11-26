using System.ComponentModel.DataAnnotations;
namespace gym.Data.Dtos
    {
        public class CreateSubscriptionDto
        {

            [Required] public int TraineeId { get; set; }
            [Required] public int PlanId { get; set; }
            public DateOnly? StartDate { get; set; }          // الافتراضي النهارده

            public decimal? DiscountedPrice { get; set; }     // اختياري: لو فيه خصم

            [Range(0, 1000000)]
            public decimal InitialPayment { get; set; }       // اللي دفعه دلوقتي (ممكن 0)
            public string? PaymentMethod { get; set; }
            public string? Notes { get; set; }

    }
    }

