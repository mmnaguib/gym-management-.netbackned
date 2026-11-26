using gym.Data.Models;

namespace gym.Data.Dtos
{
    public class StaffDto
    {
        public string UserId { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string? Phone { get; set; }
        public StaffType Type { get; set; }
        public decimal BasicSalary { get; set; }
    }
}
