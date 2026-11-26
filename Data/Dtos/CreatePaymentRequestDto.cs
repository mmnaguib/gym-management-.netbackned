using System.ComponentModel.DataAnnotations;

namespace gym.Data.Dtos
{
    public class CreatePaymentRequestDto
    {
        [Required] public int SubscriptionId { get; set; }
        [Range(0.01, 1000000)] public decimal Amount { get; set; }
        [Required] public string PaymentMethod { get; set; } = "";
        public string? Notes { get; set; }
    }
}
