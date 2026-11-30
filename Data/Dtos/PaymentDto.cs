using gym.Data.Models;
using System.ComponentModel.DataAnnotations;

namespace gym.Data.Dtos
{
    public class PaymentDto
    {

        // اختيارية — كانت string عادية فالـ API كان بيرفض الدفعة لو الملاحظات فاضية
        public string? Notes { get; set; }
        [Required]
        public int SubscriptionId { get; set; }
        public string? PaymentMethod { get; set; }
        [Required]
        public decimal Amount { get; set; }

    }
}
