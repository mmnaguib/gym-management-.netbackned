using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    // الإضافة/التعديل/الإيقاف لازم Allowed — ViewRenew عرض وتجديد بس
    [RequireModule(PermissionModules.Plans, FullAccess = true)]
    public class PlansController : ControllerBase
    {
        protected readonly AppDbContext _context;

        public PlansController(AppDbContext context)
        {
            _context = context;
        }

        // قائمة الباقات بتستخدم في شاشات العملاء/تسجيل عميل/المدفوعات كمان
        [HttpGet]
        [RequireModule(PermissionModules.Plans, PermissionModules.Trainees, PermissionModules.NewTrainee, PermissionModules.Payments)]
        public async Task<IActionResult> GetPlans([FromQuery] bool includeInactive = false)
{
    var query = _context.Plans.AsNoTracking();
    if (!includeInactive) query = query.Where(p => p.IsActive);

    var plans = (await query.ToListAsync())
        .OrderByDescending(p => p.IsActive).ThenBy(p => p.ApproxDays).ThenBy(p => p.Price)
        .ToList();

    // العرض الشغال النهارده على كل باقة (لو فيه) — السعر بعد الخصم بيظهر في التسجيل والتجديد
    var running = await OfferQueries.RunningOffersAsync(_context, AppClock.TodayDate);
    return Ok(plans.Select(p =>
    {
        var best = OfferQueries.Best(running, p.Id, p.Price);
        return new
        {
            p.Id,
            p.Name,
            p.Description,
            p.Price,
            p.DurationInMonths,
            p.DurationUnit,
            p.SessionsPerWeek,
            p.TotalSessions,
            p.FreezeDaysAllowed,
            p.IsActive,
            OfferPrice = best?.FinalPrice,
            Offer = best == null ? null : new
            {
                best.Offer.Id,
                best.Offer.Name,
                DiscountLabel = OfferQueries.DiscountLabel(best.Offer),
                Discount = best.Discount,
                best.Offer.EndDate
            }
        };
    }));
}
        
        private static string? Validate(PlanDto dto)
        {
            var unit = dto.DurationUnit ?? PlanDurationUnits.Month;
            if (!PlanDurationUnits.All.Contains(unit)) return "وحدة المدة غير صحيحة";
            var max = unit == PlanDurationUnits.Day ? 366 : unit == PlanDurationUnits.Week ? 104 : 36;
            if (dto.DurationInMonths < 1 || dto.DurationInMonths > max) return $"المدة لازم تكون من ١ لـ {max}";
            if (string.IsNullOrWhiteSpace(dto.Name)) return "اكتب اسم الباقة";
            return null;
        }

        // إجمالي الحصص: من الحصص الأسبوعية × عدد الأسابيع، أو رقم ثابت (حصة واحدة / 12 حصة ...)
        private static void Apply(Plan plan, PlanDto dto)
        {
            plan.Name = dto.Name.Trim();
            plan.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
            plan.Price = dto.Price;
            plan.DurationInMonths = dto.DurationInMonths;
            plan.DurationUnit = dto.DurationUnit ?? PlanDurationUnits.Month;
            plan.SessionsPerWeek = dto.SessionsPerWeek;
            plan.TotalSessions = dto.SessionsPerWeek.HasValue
                ? dto.SessionsPerWeek.Value * plan.ApproxWeeks
                : dto.TotalSessions;
            plan.FreezeDaysAllowed = dto.FreezeDaysAllowed;
            plan.IsActive = dto.IsActive;
        }

        [HttpPost]
        public async Task<IActionResult> CreatePlan([FromBody] PlanDto dto)
        {
            var invalid = Validate(dto);
            if (invalid != null) return BadRequest(new { message = invalid });
            var name = dto.Name.Trim();

            if (await _context.Plans.AnyAsync(p => p.Name == name))
                return Conflict(new { message = "اسم الباقة موجود بالفعل" });

            var plan = new Plan();
            Apply(plan, dto);

            _context.Plans.Add(plan);
            await _context.SaveChangesAsync();

            await AuditLogger.Log(_context, User.StaffName(), "إضافة باقة", $"{plan.Name} — {plan.Price:0.##} ج.م");
            return Ok(new { plan.Id, message = "تم إضافة الباقة" });
        }
        [HttpPut("{id:int}")]

        public async Task<IActionResult> UpdatePlan(int id, [FromBody] PlanDto dto)
        {
            var plan = await _context.Plans.FindAsync(id);
            if (plan == null) return NotFound(new { message = "الباقة غير موجودة" });

            var invalid = Validate(dto);
            if (invalid != null) return BadRequest(new { message = invalid });
            var name = dto.Name.Trim();
            if (await _context.Plans.AnyAsync(p => p.Name == name && p.Id != id))
                return Conflict(new { message = "اسم الباقة موجود بالفعل" });

            Apply(plan, dto);

            await _context.SaveChangesAsync();
            return Ok(new { plan.Id, message = "تم تعديل الباقة" });
        }
        [HttpDelete("{id}")]

        public async Task<IActionResult> DeletePlan(int id)
        {
            var plan = await _context.Plans.FindAsync(id);
            if (plan == null)
            {
                return NotFound(new { message = "الخطة غير موجودة" });
            }
            plan.IsActive = false;
            //_context.Plans.Remove(plan);
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم الغاء تفعيل الباقة" });
        }
    }
}
