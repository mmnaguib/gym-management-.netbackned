using gym.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace gym.Data
{
    public static class OfferQueries
    {
        public record AppliedOffer(PlanOffer Offer, decimal Discount, decimal FinalPrice);

        /// <summary>العروض الشغالة في يوم معيّن (لكل الباقات)</summary>
        public static Task<List<PlanOffer>> RunningOffersAsync(AppDbContext ctx, DateOnly day) =>
            ctx.PlanOffers.AsNoTracking()
                .Where(o => o.IsActive && o.StartDate <= day && o.EndDate >= day)
                .ToListAsync();

        /// <summary>أحسن عرض للعميل على الباقة دي (أكبر خصم) — null لو مفيش عرض شغال</summary>
        public static AppliedOffer? Best(IEnumerable<PlanOffer> running, int planId, decimal planPrice)
        {
            return running
                .Where(o => o.PlanId == null || o.PlanId == planId)
                .Select(o => new AppliedOffer(o, o.DiscountFor(planPrice), planPrice - o.DiscountFor(planPrice)))
                .Where(a => a.Discount > 0)
                .OrderByDescending(a => a.Discount)
                .ThenByDescending(a => a.Offer.PlanId.HasValue) // العرض الخاص بالباقة قبل العام لو نفس الخصم
                .FirstOrDefault();
        }

        public static async Task<AppliedOffer?> BestOfferAsync(AppDbContext ctx, int planId, decimal planPrice, DateOnly? day = null)
        {
            var running = await RunningOffersAsync(ctx, day ?? AppClock.TodayDate);
            return Best(running, planId, planPrice);
        }

        /// <summary>
        /// السعر النهائي للاشتراك:
        ///  - لو الموظف كتب سعر بخصم يدوي → ده السعر (والخصم = الفرق من سعر الباقة)
        ///  - غير كده → سعر الباقة بعد أحسن عرض شغال (لو فيه)
        /// </summary>
        public static async Task<(decimal Price, decimal Discount, int? OfferId)> ResolvePriceAsync(
            AppDbContext ctx, Plan plan, decimal? manualPrice)
        {
            var offer = await BestOfferAsync(ctx, plan.Id, plan.Price);
            if (manualPrice.HasValue)
            {
                var p = manualPrice.Value;
                // لو السعر اليدوي هو نفسه سعر العرض نعتبره العرض
                var offerId = offer != null && p == offer.FinalPrice ? offer.Offer.Id : (int?)null;
                return (p, Math.Max(0, plan.Price - p), offerId);
            }
            if (offer != null) return (offer.FinalPrice, offer.Discount, offer.Offer.Id);
            return (plan.Price, 0, null);
        }

        public static string DiscountLabel(PlanOffer o) =>
            o.DiscountType == OfferDiscountTypes.Percent ? $"{o.Value:0.##}%" : $"{o.Value:0.##} ج.م";
    }
}
