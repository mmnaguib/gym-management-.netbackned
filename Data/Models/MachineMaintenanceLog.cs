namespace gym.Data.Models
{
    public class MachineMaintenanceLog
    {
        public int Id { get; set; }
        public int MachineId { get; set; }
        public Machine Machine { get; set; }
        public DateOnly Date { get; set; }
        public decimal Cost { get; set; }
        public string? Notes { get; set; }
    }
}
