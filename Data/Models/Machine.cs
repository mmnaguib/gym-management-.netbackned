namespace gym.Data.Models
{
    public class Machine
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string ConditionOfDevice { get; set; } = string.Empty;
        public string Brand { get; set; } = string.Empty;

        public DateOnly DateOfPurchase { get; set; }
        public DateOnly? DateOfLastentaince { get; set; }


    }
}
