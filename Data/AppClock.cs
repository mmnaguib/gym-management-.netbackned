namespace gym.Data
{
    /// <summary>
    /// ساعة الجيم الموحّدة: كل التواريخ في السيستم بتتسجل بتوقيت مصر (مع التوقيت الصيفي).
    /// بنحسبها من UTC + منطقة القاهرة، فمش بتعتمد على ساعة السيرفر —
    /// لو السيستم اترفع على سيرفر بتوقيت تاني، التواريخ والتقارير هتفضل صح.
    ///
    /// استثناءات مقصودة: الـ JWT (لازم UTC) والشات (بيتخزن UTC والواجهة بتحوّله).
    /// </summary>
    public static class AppClock
    {
        // اسم المنطقة في SQL Server (sys.time_zone_info) — بيستخدم في تصحيح الداتا القديمة
        public const string SqlTimeZone = "Egypt Standard Time";

        public static readonly TimeZoneInfo TimeZone = FindZone();

        private static TimeZoneInfo FindZone()
        {
            // Linux/macOS بيستخدموا IANA، وويندوز بيستخدم الاسم بتاعه (و.NET 6+ بيفهم الاتنين غالبًا)
            foreach (var id in new[] { "Africa/Cairo", "Egypt Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            return TimeZoneInfo.Local;
        }

        /// <summary>دلوقتي بتوقيت الجيم</summary>
        public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZone);

        /// <summary>النهاردة (الساعة 00:00) بتوقيت الجيم</summary>
        public static DateTime Today => Now.Date;

        /// <summary>تاريخ النهاردة بتوقيت الجيم</summary>
        public static DateOnly TodayDate => DateOnly.FromDateTime(Now);
    }
}
