using Microsoft.AspNetCore.Identity;

namespace gym.Data.Models
{
    public class Trainee
    {
            public int Id { get; set; }
            public string? UserId { get; set; }          
            public ApplicationUser? User { get; set; }
            public string FirstName { get; set; } = string.Empty;

        public string LastName { get; set; } = string.Empty;

        public string FullName => $"{FirstName} {LastName}";
        public string? Phone { get; set; }
            public string? CardNumber { get; set; }
        // صورة العضو (بتظهر وقت تسجيل الحضور عشان الموظف يتأكد إنه هو)
        public string? PhotoUrl { get; set; }
            public DateOnly BirthDate { get; set; }
            public int? ParentId { get; set; }
            public Parent? Parent { get; set; }

        public byte Gender { get; set; }

        public string? Address { get; set; }
        public bool IsActive { get; set; } = true;
            public DateTime CreatedAt { get; set; } = AppClock.Now;
            public ICollection<Subscription> Subscriptions { get; set; } = new List<Subscription>();
            public ICollection<Attendance> Attendance { get; set; } = new List<Attendance>();
        public ICollection<Payment> Payments { get; set; } = new List<Payment>();
        public int? CaptainId { get; set; }
        public StaffProfile? Captain { get; set; }
        public decimal? GoalWeight { get; set; }
        public decimal? Height { get; set; }

    }
}
