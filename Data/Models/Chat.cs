namespace gym.Data.Models
{
    public enum ConversationType { CaptainTrainee, ParentGym }

    public class Conversation
    {
        public int Id { get; set; }
        public ConversationType Type { get; set; }
        public int? CaptainId { get; set; }
        public StaffProfile? Captain { get; set; }
        public int? TraineeId { get; set; }
        public Trainee? Trainee { get; set; }
        public int? ParentId { get; set; }
        public Parent? Parent { get; set; }
        public DateTime LastMessageAt { get; set; } = DateTime.UtcNow;
        public List<ChatMessage> Messages { get; set; } = new();
    }

    public class ChatMessage
    {
        public int Id { get; set; }
        public int ConversationId { get; set; }
        public Conversation? Conversation { get; set; }
        public string SenderUserId { get; set; } = "";
        public string SenderRole { get; set; } = ""; // "Staff" / "trainee" / "parent"
        public string SenderName { get; set; } = "";  // نسخة محفوظة من الاسم وقت الإرسال
        public string Body { get; set; } = "";
        public DateTime SentAt { get; set; } = DateTime.UtcNow;
        public bool ReadByRecipient { get; set; } = false;
    }
}
