using System.ComponentModel.DataAnnotations;

namespace gym.Data.Dtos
{
    public class PlanDto
    {
        [Required, MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [Range(1, 24)]
        public int DurationInMonths { get; set; }

        [Range(0, 1_000_000)]
        public decimal Price { get; set; }

        [MaxLength(500)]
        public string? Description { get; set; }

        [Range(1, 7)]
        public int? SessionsPerWeek { get; set; }

        [Range(1, 1000)]
        public int? TotalSessions { get; set; }

        [Range(0, 365)]
        public int FreezeDaysAllowed { get; set; }

        public bool IsActive { get; set; } = true;
    }
}