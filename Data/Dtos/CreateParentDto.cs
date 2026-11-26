using System.ComponentModel.DataAnnotations;

namespace gym.Data.Dtos
{
    public class CreateParentDto
    {

        [Required, MaxLength(50)]
        public string FirstName { get; set; } = string.Empty;
        [Required, MaxLength(50)]
        public string LastName { get; set; } = string.Empty;
        [MaxLength(11)]
        public string? Phone { get; set; }
        public string? Relation { get; set; }

    }
}