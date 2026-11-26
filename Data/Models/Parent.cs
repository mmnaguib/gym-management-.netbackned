namespace gym.Data.Models
{
    public class Parent
    {
        public int Id { get; set; }
        public string UserId { get; set; } = string.Empty;
        public ApplicationUser User { get; set; } = null!;
        public string FirstName { get; set; } = string.Empty;

        public string LastName { get; set; } = string.Empty;
        public string FullName => $"{FirstName} {LastName}"; 
        public string? Phone { get; set; }
        public string? Relation { get; set; }       // أب / أم / آخر
        public ICollection<Trainee> Trainees { get; set; } = new List<Trainee>();
    }
}
