namespace gym.Data.Models
{
    public class GymScheduleSlot
    {
        public int Id { get; set; }
        public DayOfWeek DayOfWeek { get; set; }
        public byte Gender { get; set; }         
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }   
    }

}
