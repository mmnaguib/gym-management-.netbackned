using gym.Eums;
using Microsoft.EntityFrameworkCore;

namespace gym.Data
{
    // استعلامات مشتركة بين لوحة التحكم وصفحة التجديدات
    public static class GymQueries
    {
        public static DateOnly Today => AppClock.TodayDate;

        public static async Task<int> GetReminderDaysAsync(AppDbContext ctx)
        {
            var raw = await ctx.Settings
                .Where(s => s.Key == SettingKeys.SubscriptionReminderDays)
                .Select(s => s.Value)
                .FirstOrDefaultAsync();
            return int.TryParse(raw, out var d) && d > 0 ? d : 7;
        }

        public class RenewalRow
        {
            public int TraineeId { get; set; }
            public string TraineeName { get; set; } = "";
            public string? Phone { get; set; }
            public int SubscriptionId { get; set; }
            public int PlanId { get; set; }
            public string PlanName { get; set; } = "";
            public decimal PlanPrice { get; set; }
            public bool PlanActive { get; set; }
            public DateOnly EndDate { get; set; }
            // موجب = فاضل كام يوم، سالب = منتهي من كام يوم
            public int DaysLeft { get; set; }
            // فلوس متبقية على الاشتراك الحالي
            public decimal Remaining { get; set; }
            // سعر التجديد بعد العرض الشغال (لو فيه)
            public decimal? OfferPrice { get; set; }
            public string? OfferName { get; set; }
        }

        /// <summary>
        /// المتدربين اللي آخر اشتراك ليهم بينتهي خلال aheadDays يوم،
        /// أو انتهى خلال آخر expiredDays يوم ومجددوش.
        /// </summary>
        public static async Task<List<RenewalRow>> GetRenewalsAsync(AppDbContext ctx, int aheadDays, int expiredDays)
        {
            var today = Today;
            var minEnd = today.AddDays(-expiredDays);
            var maxEnd = today.AddDays(aheadDays);

            var rows = await ctx.Subscriptions
                .Where(s => s.Trainee.IsActive && s.EndDate >= minEnd && s.EndDate <= maxEnd)
                // آخر اشتراك للمتدرب بس (لو جدد خلاص مش هيظهر)
                .Where(s => !ctx.Subscriptions.Any(o => o.TraineeId == s.TraineeId && o.EndDate > s.EndDate))
                .Select(s => new
                {
                    s.Id,
                    s.TraineeId,
                    s.Trainee.FirstName,
                    s.Trainee.LastName,
                    s.Trainee.Phone,
                    ParentPhone = s.Trainee.Parent != null ? s.Trainee.Parent.Phone : null,
                    s.PlanId,
                    PlanName = s.Plan.Name,
                    PlanPrice = s.Plan.Price,
                    PlanActive = s.Plan.IsActive,
                    s.EndDate,
                    s.Price,
                    Paid = s.Payments.Sum(p => (decimal?)(p.Amount - p.RefundedAmount)) ?? 0
                })
                .ToListAsync();

            var running = await OfferQueries.RunningOffersAsync(ctx, today);

            var result = rows
                .GroupBy(r => r.TraineeId)
                .Select(g => g.OrderByDescending(r => r.Id).First())
                .Select(r => new RenewalRow
                {
                    TraineeId = r.TraineeId,
                    TraineeName = $"{r.FirstName} {r.LastName}",
                    Phone = string.IsNullOrWhiteSpace(r.Phone) ? r.ParentPhone : r.Phone,
                    SubscriptionId = r.Id,
                    PlanId = r.PlanId,
                    PlanName = r.PlanName,
                    PlanPrice = r.PlanPrice,
                    PlanActive = r.PlanActive,
                    EndDate = r.EndDate,
                    DaysLeft = r.EndDate.DayNumber - today.DayNumber,
                    Remaining = Math.Max(0, r.Price - r.Paid)
                })
                .OrderBy(r => r.DaysLeft)
                .ToList();

            foreach (var r in result)
            {
                var best = OfferQueries.Best(running, r.PlanId, r.PlanPrice);
                if (best == null) continue;
                r.OfferPrice = best.FinalPrice;
                r.OfferName = best.Offer.Name;
            }
            return result;
        }
    }
}
