using System.ComponentModel.DataAnnotations;

namespace gym.Data.Dtos
{
    public class CreateTraineeDto
    {
        [Required, MaxLength(50)]
        public string FirstName { get; set; } = string.Empty;
        [Required, MaxLength(50)] 
        public string LastName { get; set; } = string.Empty;
        [MaxLength(20)] 
        public string? Phone { get; set; }
        public byte Gender {get; set; }
        public string? CardNumber { get; set; }
        [Required] 
        public DateOnly BirthDate { get; set; }
        public string? Address { get; set; }
        public int? ParentId { get; set; }
    }
}
