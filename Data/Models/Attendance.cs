namespace gym.Data.Models
{
    public class Attendance
    {
        public int Id { get; set; }
        public int TraineeId { get; set; }
        public int SubscriptionId { get; set; }
        public DateTime CheckInTime { get; set; }
        public string Method { get; set; } = "Card";   // Card / Manual
        public string? RecordedByUserId { get; set; }    // الموظف اللي سجّل
        public Trainee Trainee { get; set; } = null!;
        public Subscription Subscription { get; set; } = null!;
    }
}
