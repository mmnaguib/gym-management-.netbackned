using gym.Data.Models;

namespace gym.Data.Dtos
{
    public class ParentDto
    {
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string? Phone { get; set; }

        public string? Relation { get; set; }       // أب / أم / آخر
    }
}
