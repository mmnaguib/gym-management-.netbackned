using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    /// <summary>
    /// عروض الباقات لفترة محددة: خصم نسبة (مثلاً 20%) أو مبلغ ثابت، على باقة معيّنة أو كل الباقات،
    /// من تاريخ لتاريخ (يوم واحد أو كام يوم). بيتطبق تلقائي على الاشتراك الجديد والتجديد وتغيير الباقة.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Offers, FullAccess = true)]
    public class OffersController : ControllerBase
    {
        private readonly AppDbContext _context;
        public OffersController(AppDbContext context) => _context = context;

        private string StaffName =>
            User.StaffName();

        public class OfferDto
        {
            public string? Name { get; set; }
            public int? PlanId { get; set; }             // null = كل الباقات
            public string? DiscountType { get; set; }    // Percent / Amount
            public decimal Value { get; set; }
            public DateOnly StartDate { get; set; }
            public DateOnly? EndDate { get; set; }       // أو DurationDays
            public int? DurationDays { get; set; }       // مثلاً 3 = النهارده + يومين
            public bool IsActive { get; set; } = true;
        }

        private static string Status(PlanOffer o, DateOnly today) =>
            !o.IsActive ? "Stopped"
            : o.EndDate < today ? "Ended"
            : o.StartDate > today ? "Upcoming"
            : "Running";

        // GET api/Offers — كل العروض (الشغالة الأول)
        [HttpGet]
        [RequireModule(PermissionModules.Offers, PermissionModules.Plans, PermissionModules.NewTrainee)]
        public async Task<IActionResult> GetAll()
        {
            var today = AppClock.TodayDate;
            var offers = await _context.PlanOffers.AsNoTracking()
                .Select(o => new
                {
                    Offer = o,
                    PlanName = o.Plan != null ? o.Plan.Name : null,
                    PlanPrice = o.Plan != null ? (decimal?)o.Plan.Price : null,
                    UsedCount = _context.Subscriptions.Count(s => s.OfferId == o.Id),
                    TotalDiscount = _context.Subscriptions.Where(s => s.OfferId == o.Id).Sum(s => (decimal?)s.DiscountAmount) ?? 0
                })
                .ToListAsync();

            var order = new Dictionary<string, int> { ["Running"] = 0, ["Upcoming"] = 1, ["Stopped"] = 2, ["Ended"] = 3 };
            return Ok(offers
                .Select(x => new
                {
                    x.Offer.Id,
                    x.Offer.Name,
                    x.Offer.PlanId,
                    PlanName = x.PlanName ?? "كل الباقات",
                    x.Offer.DiscountType,
                    x.Offer.Value,
                    DiscountLabel = OfferQueries.DiscountLabel(x.Offer),
                    PriceAfter = x.PlanPrice.HasValue ? x.PlanPrice.Value - x.Offer.DiscountFor(x.PlanPrice.Value) : (decimal?)null,
                    x.Offer.StartDate,
                    x.Offer.EndDate,
                    Days = x.Offer.EndDate.DayNumber - x.Offer.StartDate.DayNumber + 1,
                    DaysLeft = Math.Max(0, x.Offer.EndDate.DayNumber - today.DayNumber + 1),
                    x.Offer.IsActive,
                    Status = Status(x.Offer, today),
                    x.Offer.StaffName,
                    x.Offer.CreatedAt,
                    x.UsedCount,
                    x.TotalDiscount
                })
                .OrderBy(x => order[x.Status])
                .ThenBy(x => x.StartDate)
                .ToList());
        }

        // GET api/Offers/price?planId=3 — سعر الباقة بعد العرض الشغال النهارده
        [HttpGet("price")]
        [RequireModule(PermissionModules.Offers, PermissionModules.Plans, PermissionModules.NewTrainee, PermissionModules.Trainees)]
        public async Task<IActionResult> GetPrice([FromQuery] int planId)
        {
            var plan = await _context.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId);
            if (plan == null) return NotFound(new { message = "الباقة غير موجودة" });
            var best = await OfferQueries.BestOfferAsync(_context, plan.Id, plan.Price);
            return Ok(new
            {
                PlanId = plan.Id,
                PlanPrice = plan.Price,
                FinalPrice = best?.FinalPrice ?? plan.Price,
                Discount = best?.Discount ?? 0,
                Offer = best == null ? null : new
                {
                    best.Offer.Id,
                    best.Offer.Name,
                    DiscountLabel = OfferQueries.DiscountLabel(best.Offer),
                    best.Offer.EndDate
                }
            });
        }

        private async Task<(PlanOffer? offer, IActionResult? error)> BuildAsync(OfferDto dto, PlanOffer? existing = null)
        {
            var name = dto.Name?.Trim() ?? "";
            if (name.Length == 0) return (null, BadRequest(new { message = "اكتب اسم العرض" }));
            if (name.Length > 100) return (null, BadRequest(new { message = "اسم العرض طويل" }));

            var type = dto.DiscountType == OfferDiscountTypes.Amount ? OfferDiscountTypes.Amount : OfferDiscountTypes.Percent;
            if (dto.Value <= 0) return (null, BadRequest(new { message = "قيمة الخصم لازم تكون أكبر من صفر" }));
            if (type == OfferDiscountTypes.Percent && dto.Value > 100)
                return (null, BadRequest(new { message = "النسبة مينفعش تزيد عن ١٠٠٪" }));

            if (dto.PlanId.HasValue)
            {
                var plan = await _context.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == dto.PlanId.Value);
                if (plan == null) return (null, BadRequest(new { message = "الباقة غير موجودة" }));
                if (type == OfferDiscountTypes.Amount && dto.Value > plan.Price)
                    return (null, BadRequest(new { message = $"الخصم أكبر من سعر الباقة ({plan.Price:0.##})" }));
            }

            var end = dto.EndDate
                ?? (dto.DurationDays is > 0 ? dto.StartDate.AddDays(dto.DurationDays.Value - 1) : dto.StartDate);
            if (end < dto.StartDate) return (null, BadRequest(new { message = "تاريخ النهاية قبل البداية" }));
            if (end.DayNumber - dto.StartDate.DayNumber > 366)
                return (null, BadRequest(new { message = "العرض مينفعش يزيد عن سنة" }));

            var offer = existing ?? new PlanOffer { CreatedAt = AppClock.Now, StaffName = StaffName };
            offer.Name = name;
            offer.PlanId = dto.PlanId;
            offer.DiscountType = type;
            offer.Value = dto.Value;
            offer.StartDate = dto.StartDate;
            offer.EndDate = end;
            offer.IsActive = dto.IsActive;
            return (offer, null);
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] OfferDto dto)
        {
            var (offer, error) = await BuildAsync(dto);
            if (error != null) return error;

            _context.PlanOffers.Add(offer!);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "إضافة عرض",
                $"{offer!.Name} — خصم {OfferQueries.DiscountLabel(offer)} من {offer.StartDate:yyyy-MM-dd} لـ {offer.EndDate:yyyy-MM-dd}");
            return Ok(new { offer.Id, message = "تم إضافة العرض" });
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] OfferDto dto)
        {
            var offer = await _context.PlanOffers.FindAsync(id);
            if (offer == null) return NotFound(new { message = "العرض غير موجود" });

            var (_, error) = await BuildAsync(dto, offer);
            if (error != null) return error;

            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "تعديل عرض",
                $"{offer.Name} — خصم {OfferQueries.DiscountLabel(offer)} من {offer.StartDate:yyyy-MM-dd} لـ {offer.EndDate:yyyy-MM-dd}");
            return Ok(new { offer.Id, message = "تم تعديل العرض" });
        }

        // POST api/Offers/5/toggle — إيقاف / تشغيل العرض
        [HttpPost("{id:int}/toggle")]
        public async Task<IActionResult> Toggle(int id)
        {
            var offer = await _context.PlanOffers.FindAsync(id);
            if (offer == null) return NotFound(new { message = "العرض غير موجود" });

            offer.IsActive = !offer.IsActive;
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, offer.IsActive ? "تشغيل عرض" : "إيقاف عرض", offer.Name);
            return Ok(new { offer.Id, offer.IsActive, message = offer.IsActive ? "تم تشغيل العرض" : "تم إيقاف العرض" });
        }

        // DELETE api/Offers/5 — بيتمسح لو محدش اشترك بيه، غير كده بيتوقف بس (عشان التقارير)
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var offer = await _context.PlanOffers.FindAsync(id);
            if (offer == null) return NotFound(new { message = "العرض غير موجود" });

            if (await _context.Subscriptions.AnyAsync(s => s.OfferId == id))
            {
                offer.IsActive = false;
                await _context.SaveChangesAsync();
                await AuditLogger.Log(_context, StaffName, "إيقاف عرض", $"{offer.Name} (مستخدم في اشتراكات فاتوقف بدل الحذف)");
                return Ok(new { message = "العرض مستخدم في اشتراكات، فاتوقف بدل ما يتمسح" });
            }

            _context.PlanOffers.Remove(offer);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "حذف عرض", offer.Name);
            return Ok(new { message = "تم حذف العرض" });
        }
    }
}
