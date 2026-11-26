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

    var plans = await query.OrderByDescending(p => p.IsActive).ThenBy(p => p.DurationInMonths).ToListAsync();
    return Ok(plans);
}
        
        [HttpPost]
        public async Task<IActionResult> CreatePlan([FromBody] PlanDto dto)
        {
            var name = dto.Name.Trim();

            if (await _context.Plans.AnyAsync(p => p.Name == name))
                return Conflict(new { message = "اسم الباقة موجود بالفعل" });

            var plan = new Plan
            {
                Name = name,
                Description = dto.Description,
                Price = dto.Price,
                DurationInMonths = dto.DurationInMonths,
                SessionsPerWeek = dto.SessionsPerWeek,
                TotalSessions = dto.SessionsPerWeek.HasValue
                    ? dto.SessionsPerWeek.Value * 4 * dto.DurationInMonths
                    : null,
                FreezeDaysAllowed = dto.FreezeDaysAllowed,
                IsActive = dto.IsActive
            };

            _context.Plans.Add(plan);
            await _context.SaveChangesAsync();

            return Ok(new { plan.Id, message = "تم إضافة الباقة" });
        }
        [HttpPut("{id:int}")]

        public async Task<IActionResult> UpdatePlan(int id, [FromBody] PlanDto dto)
        {
            var plan = await _context.Plans.FindAsync(id);
            if (plan == null) return NotFound(new { message = "الباقة غير موجودة" });

            var name = dto.Name.Trim();
            if (await _context.Plans.AnyAsync(p => p.Name == name && p.Id != id))
                return Conflict(new { message = "اسم الباقة موجود بالفعل" });

            plan.Name = name;
            plan.Description = dto.Description;
            plan.Price = dto.Price;
            plan.DurationInMonths = dto.DurationInMonths;
            plan.SessionsPerWeek = dto.SessionsPerWeek;
            plan.TotalSessions = dto.SessionsPerWeek.HasValue
                ? dto.SessionsPerWeek.Value * 4 * dto.DurationInMonths
                : null;
            plan.FreezeDaysAllowed = dto.FreezeDaysAllowed;
            plan.IsActive = dto.IsActive;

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
