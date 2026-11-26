using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    // endpoints الموظفين: شاشة تسجيل عميل جديد / العملاء — endpoints ولي الأمر عليها [SkipModuleCheck]
    [RequireModule(PermissionModules.NewTrainee, PermissionModules.Trainees)]
    public class ParentsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        public ParentsController(AppDbContext context, UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        private string? CurrentUserId =>
            User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);

        [HttpGet]
        [Authorize(Roles = AppRoles.Staff)]
        public async Task<IActionResult> GetParents()
        {
            var parents = await _context.Parents
                .AsNoTracking()
                .OrderBy(p => p.FirstName)
                .Select(p => new { p.Id, p.FirstName, p.LastName, p.Phone, p.Relation })
                .ToListAsync();
            return Ok(parents);
        }

        // بيانات ولي الأمر وأبنائه، من غير ما يحتاج يعرف الـ userId بتاعه مقدمًا
        [HttpGet("me")]
        [Authorize(Roles = AppRoles.Parent)]
        [SkipModuleCheck]
        public async Task<IActionResult> GetMe()
        {
            var currentUserId = CurrentUserId;
            if (string.IsNullOrEmpty(currentUserId))
                return Unauthorized(new { message = "تعذر التحقق من هوية المستخدم" });

            var result = await LoadParentWithChildren(currentUserId);
            if (result == null) return NotFound(new { message = "ولي الأمر غير موجود" });
            return Ok(result);
        }

        [HttpGet("{userId}/children")]
        [Authorize(Roles = AppRoles.Parent)]
        [SkipModuleCheck]
        public async Task<IActionResult> GetChildren(string userId)
        {
            var currentUserId = CurrentUserId;
            if (string.IsNullOrEmpty(currentUserId))
                return Unauthorized(new { message = "تعذر التحقق من هوية المستخدم" });

            if (userId != currentUserId)
                return Forbid();

            var result = await LoadParentWithChildren(userId);
            if (result == null) return NotFound(new { message = "ولي الأمر غير موجود" });
            return Ok(result);
        }

        // حضور ابن معيّن لشهر معيّن — بتحقق ملكية: الابن ده لازم يكون تابع لولي الأمر صاحب التوكن
        [HttpGet("children/{childId}/attendance")]
        [Authorize(Roles = AppRoles.Parent)]
        [SkipModuleCheck]
        public async Task<IActionResult> GetChildAttendance(int childId, [FromQuery] int year, [FromQuery] int month)
        {
            var currentUserId = CurrentUserId;
            if (string.IsNullOrEmpty(currentUserId))
                return Unauthorized(new { message = "تعذر التحقق من هوية المستخدم" });

            var belongsToParent = await _context.Trainees
                .AsNoTracking()
                .AnyAsync(t => t.Id == childId && t.Parent != null && t.Parent.UserId == currentUserId);
            if (!belongsToParent) return Forbid();

            var start = new DateTime(year, month, 1);
            var end = start.AddMonths(1);

            var dates = await _context.Attendance
                .Where(a => a.TraineeId == childId && a.CheckInTime >= start && a.CheckInTime < end)
                .Select(a => a.CheckInTime)
                .ToListAsync();

            return Ok(dates.Select(d => DateOnly.FromDateTime(d).ToString("yyyy-MM-dd")).Distinct());
        }

        private async Task<object?> LoadParentWithChildren(string userId)
        {
            var parent = await _context.Parents
                .AsNoTracking()
                .Include(p => p.Trainees)
                    .ThenInclude(t => t.Subscriptions)
                        .ThenInclude(s => s.Plan)
                .Include(p => p.Trainees)
                    .ThenInclude(t => t.Subscriptions)
                        .ThenInclude(s => s.Payments)
                .FirstOrDefaultAsync(p => p.UserId == userId);

            if (parent == null) return null;

            var children = parent.Trainees.Select(t => new
            {
                t.Id,
                t.FirstName,
                t.LastName,
                FullName = $"{t.FirstName} {t.LastName}".Trim(),
                t.Phone,
                Subscriptions = t.Subscriptions
                    .OrderByDescending(s => s.StartDate)
                    .Select(s => new
                    {
                        s.Id,
                        s.PlanId,
                        PlanName = s.Plan?.Name,
                        s.StartDate,
                        s.EndDate,
                        s.Price,
                        s.TotalSessions,
                        Payments = s.Payments
                            .OrderByDescending(p => p.Date)
                            .Select(p => new
                            {
                                p.Id,
                                p.Date,
                                p.Amount,
                                p.PaymentMethod,
                                p.Notes,
                                p.StaffName,
                                p.RemainingBalance
                            })
                    })
            }).ToList();

            return new { parentId = parent.Id, children };
        }

        [HttpPost]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.NewTrainee)]
        public async Task<IActionResult> CreateParent([FromBody] ParentDto parentDto)
        {
            var phone = parentDto.Phone?.Trim();
            if (string.IsNullOrWhiteSpace(phone))
                return BadRequest(new { message = "رقم التليفون مطلوب" });

            if (await _userManager.FindByNameAsync(phone) != null)
                return Conflict(new { message = "رقم التليفون مستخدم بالفعل" });

            await using var tx = await _context.Database.BeginTransactionAsync();

            var tempPassword = PasswordHelper.GenerateTemp();
            var user = new ApplicationUser
            {
                UserName = phone,
                PhoneNumber = phone,
                MustChangePassword = true,
                Email = $"{phone}@gym.com"
            };

            var result = await _userManager.CreateAsync(user, tempPassword);
            if (!result.Succeeded)
                return BadRequest(new { message = string.Join(", ", result.Errors.Select(e => e.Description)) });

            var roleResult = await _userManager.AddToRoleAsync(user, AppRoles.Parent);
            if (!roleResult.Succeeded)
                return BadRequest(new { message = "تعذر إسناد الدور" });

            var parent = new Parent
            {
                UserId = user.Id,
                FirstName = parentDto.FirstName.Trim(),
                LastName = parentDto.LastName.Trim(),
                Phone = phone,
                Relation = parentDto.Relation
            };

            _context.Parents.Add(parent);
            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            return Ok(new
            {
                parentId = parent.Id,
                message = "تم تسجيل ولي الأمر",
                userName = phone,
                tempPassword
            });
        }
    }
}