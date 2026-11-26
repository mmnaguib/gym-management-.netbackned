namespace gym.Data.Dtos
{
    public class UpdateSettingsDto
    {
        public string GymName { get; set; }

        public string GymAddress { get; set; }

        public string GymPhone { get; set; }

        public int SubscriptionReminderDays { get; set; }

        public string PrimaryColor { get; set; }

        // اختيارية — بتظهر في الصفحة العامة للجيم
        public string? GymAbout { get; set; }
        public string? WorkingHours { get; set; }
        public string? WhatsAppNumber { get; set; }
        public string? FacebookUrl { get; set; }
        public string? InstagramUrl { get; set; }
    }
}
