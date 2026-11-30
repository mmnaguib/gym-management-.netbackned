namespace gym.Data
{
    /// <summary>العدد والمعدود في رسايل السيرفر (نفس قواعد utils/arabic.ts في الواجهة)</summary>
    public static class ArabicText
    {
        public record Forms(string One, string Two, string Few, string Many, string Single);

        public static readonly Forms Days = new("يوم واحد", "يومان", "أيام", "يومًا", "يوم");
        public static readonly Forms Hours = new("ساعة واحدة", "ساعتان", "ساعات", "ساعة", "ساعة");
        public static readonly Forms Subscriptions = new("اشتراك واحد", "اشتراكان", "اشتراكات", "اشتراكًا", "اشتراك");
        public static readonly Forms Payments = new("دفعة واحدة", "دفعتان", "دفعات", "دفعة", "دفعة");
        public static readonly Forms Members = new("عميل واحد", "عميلان", "عملاء", "عميلًا", "عميل");

        /// <summary>١ يوم واحد · ٢ يومان · ٣–١٠ أيام · ١١–٩٩ يومًا · ١٠٠ يوم</summary>
        public static string Count(int n, Forms f)
        {
            var abs = Math.Abs(n);
            if (abs == 1) return f.One;
            if (abs == 2) return f.Two;
            var rest = abs % 100;
            var word = rest is >= 3 and <= 10 ? f.Few : rest is >= 11 and <= 99 ? f.Many : f.Single;
            return $"{abs} {word}";
        }
    }
}
