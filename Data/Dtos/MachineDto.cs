using System.ComponentModel.DataAnnotations;

namespace gym.Data.Dtos
{
    public class MachineDto
    {
        [Required, MaxLength(200)]
        public string Name { get; set; } = string.Empty;
        [MaxLength(100)]
        public string ConditionOfDevice { get; set; } = string.Empty;
        [MaxLength(100)]
        public string Brand { get; set; } = string.Empty;
        public DateOnly DateOfPurchase { get; set; }
        public DateOnly? DateOfLastentaince { get; set; }

        [MaxLength(500)]
        public string? Description { get; set; }
        /// <summary>null = سيبه زي ما هو (الواجهات القديمة مش بتبعته)</summary>
        public bool? ShowOnPublicPage { get; set; }
    }
}
