using gym.Data;
using gym.Data.Models;

public enum StaffType
{
    Manager = 1,
    Captain = 2,
    Reception = 3
}

public class StaffProfile
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string FullName => $"{FirstName} {LastName}";
    public string? Phone { get; set; }
    public StaffType Type { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = AppClock.Now;

    public decimal BasicSalary { get; set; }
}