namespace gym.Data.Dtos
{
    public class MachineMaintenanceLogDto
    {
        public int MachineId { get; set; }
        public DateOnly Date { get; set; }
        public decimal Cost { get; set; }
        public string? Notes { get; set; }
        public int? ExpenseId { get; set; }
    }
}
