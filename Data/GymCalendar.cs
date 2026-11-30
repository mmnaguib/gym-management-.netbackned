using gym.Data.Models;
using gym.Eums;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace gym.Data
{
    public static class HolidayTypes
    {
        public const string Official = "Official"; // إجازة رسمية
        public const string Other = "Other";       // إجازة تانية (صيانة، ظروف ...)

        public static readonly string[] All = { Official, Other };
    }

    /// <summary>إجازة في فترة (يوم واحد أو أكتر) — From و To شاملين</summary>
    public class GymHoliday
    {
        public int Id { get; set; }
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Type { get; set; } = HolidayTypes.Official;
    }

    /// <summary>
    /// تقويم الجيم: الإجازة الأسبوعية الثابتة (افتراضيًا الجمعة) + الإجازات الرسمية/الأخرى.
    /// متخزن في جدول الإعدادات (WeeklyOffDays و Holidays) فمش محتاج migration.
    /// بيستخدم في: منع تسجيل الحضور يوم الإجازة، تقرير الغياب، متوسط الحضور، والأعضاء الغايبين.
    /// </summary>
    public class GymCalendar
    {
        private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

        // الجمعة إجازة ثابتة لو الإعداد لسه ما اتحفظش
        public static readonly DayOfWeek[] DefaultWeeklyOff = { DayOfWeek.Friday };

        public HashSet<DayOfWeek> WeeklyOff { get; init; } = new(DefaultWeeklyOff);
        public List<GymHoliday> Holidays { get; init; } = new();

        public GymHoliday? HolidayOn(DateOnly d) =>
            Holidays.FirstOrDefault(h => d >= h.From && d <= h.To);

        public bool IsWeeklyOff(DateOnly d) => WeeklyOff.Contains(d.DayOfWeek);

        public bool IsClosed(DateOnly d) => IsWeeklyOff(d) || HolidayOn(d) != null;

        /// <summary>سبب القفل بالعربي (أو null لو الجيم فاتح)</summary>
        public string? ClosedReason(DateOnly d)
        {
            var h = HolidayOn(d);
            if (h != null) return $"إجازة: {h.Name}";
            if (IsWeeklyOff(d)) return $"إجازة {ArabicDayName(d.DayOfWeek)} الأسبوعية";
            return null;
        }

        /// <summary>عدد أيام الشغل في الفترة [from, to] (شامل)</summary>
        public int OpenDays(DateOnly from, DateOnly to)
        {
            var n = 0;
            for (var d = from; d <= to; d = d.AddDays(1))
                if (!IsClosed(d)) n++;
            return n;
        }

        public static string ArabicDayName(DayOfWeek d) => d switch
        {
            DayOfWeek.Sunday => "الأحد",
            DayOfWeek.Monday => "الاثنين",
            DayOfWeek.Tuesday => "الثلاثاء",
            DayOfWeek.Wednesday => "الأربعاء",
            DayOfWeek.Thursday => "الخميس",
            DayOfWeek.Friday => "الجمعة",
            _ => "السبت",
        };

        // ================= تحميل وحفظ =================

        public static async Task<GymCalendar> LoadAsync(AppDbContext ctx)
        {
            var keys = new[] { SettingKeys.WeeklyOffDays, SettingKeys.Holidays };
            var raw = await ctx.Settings.AsNoTracking()
                .Where(s => keys.Contains(s.Key))
                .ToDictionaryAsync(s => s.Key, s => s.Value);

            return new GymCalendar
            {
                WeeklyOff = ParseWeeklyOff(raw.GetValueOrDefault(SettingKeys.WeeklyOffDays)),
                Holidays = ParseHolidays(raw.GetValueOrDefault(SettingKeys.Holidays)),
            };
        }

        // "5" أو "5,6" — لو الإعداد مش موجود أصلًا = الجمعة، ولو موجود وفاضي = مفيش إجازة أسبوعية
        public static HashSet<DayOfWeek> ParseWeeklyOff(string? raw)
        {
            if (raw == null) return new HashSet<DayOfWeek>(DefaultWeeklyOff);
            return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, out var n) ? n : -1)
                .Where(n => n >= 0 && n <= 6)
                .Select(n => (DayOfWeek)n)
                .ToHashSet();
        }

        public static List<GymHoliday> ParseHolidays(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new();
            try
            {
                return JsonSerializer.Deserialize<List<GymHoliday>>(raw, JsonOpts) ?? new();
            }
            catch (JsonException)
            {
                return new();
            }
        }

        public static async Task SaveAsync(AppDbContext ctx, HashSet<DayOfWeek> weeklyOff, List<GymHoliday> holidays)
        {
            var values = new Dictionary<string, string>
            {
                [SettingKeys.WeeklyOffDays] = string.Join(",", weeklyOff.Select(d => (int)d).OrderBy(d => d)),
                [SettingKeys.Holidays] = JsonSerializer.Serialize(
                    holidays.OrderBy(h => h.From).ToList(), JsonOpts),
            };

            var keys = values.Keys.ToList();
            var existing = await ctx.Settings.Where(s => keys.Contains(s.Key)).ToListAsync();
            foreach (var (key, value) in values)
            {
                var row = existing.FirstOrDefault(s => s.Key == key);
                if (row == null) ctx.Settings.Add(new Setting { Key = key, Value = value });
                else row.Value = value;
            }
            await ctx.SaveChangesAsync();
        }
    }
}
