using System.ComponentModel.DataAnnotations;

namespace gym.Data.Models
{
    public class Machine
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string ConditionOfDevice { get; set; } = string.Empty;
        public string Brand { get; set; } = string.Empty;

        public DateOnly DateOfPurchase { get; set; }
        public DateOnly? DateOfLastentaince { get; set; }

        // ===== الصفحة العامة =====
        /// <summary>صورة الجهاز (اختيارية)</summary>
        [MaxLength(300)]
        public string? ImageUrl { get; set; }

        /// <summary>وصف قصير يظهر للعملاء (اختياري)</summary>
        [MaxLength(500)]
        public string? Description { get; set; }

        /// <summary>يظهر في صفحة الجيم العامة؟</summary>
        public bool ShowOnPublicPage { get; set; } = true;
    }
}
