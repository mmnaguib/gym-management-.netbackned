namespace gym.Data.Dtos
{
    public class GymScheduleSlotDto
    {
        public DayOfWeek DayOfWeek { get; set; }
        public byte Gender { get; set; }
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }
    }
}
