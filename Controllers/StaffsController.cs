using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using gym.Migrations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.StaffPermissions)]
    public class StaffsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        protected readonly UserManager<ApplicationUser> _userManager;

        public StaffsController (AppDbContext context, UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        [HttpGet]
        public async Task<IActionResult> GetStaffs()
        {
            var staffs = _context.Staffs.ToList();
            return Ok(staffs);
        }

        [HttpPost]
        public async Task<IActionResult> createStaff([FromBody] StaffDto dto)
        {
            var phone = dto.Phone?.Trim();
            if (string.IsNullOrWhiteSpace(phone))
                return BadRequest(new { message = "رقم التليفون مطلوب" });

            if (await _userManager.FindByNameAsync(phone) != null)
                return Conflict(new { message = "رقم التليفون مستخدم بالفعل" });

            await using var tx = await _context.Database.BeginTransactionAsync();
            var tempPassword = PasswordHelper.GenerateTemp();
            var user = new ApplicationUser
            {
                UserName = phone,
                PasswordHash = tempPassword,
                Email = phone + "@gmail.com",
                MustChangePassword = true,
            };
            var result = await _userManager.CreateAsync(user, tempPassword);
            if (!result.Succeeded)
                return BadRequest(new { message = string.Join(", ", result.Errors.Select(e => e.Description)) });

            var addedRole = await _userManager.AddToRoleAsync(user, AppRoles.Staff);
            if (!addedRole.Succeeded)
                return BadRequest(new { message = string.Join(", ", result.Errors.Select(e => e.Description)) });

            var addStaff = new StaffProfile
            {
                FirstName = dto.FirstName,
                LastName = dto.LastName,
                Phone = phone,
                UserId = user.Id,
                Type = dto.Type,
            };

            _context.Staffs.Add(addStaff);
            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            return Ok(new
            {
                staffId = addStaff.Id,
                message = "تم تسجيل الموظف بنجاح",
                userName = phone,
                tempPassword
            });

        }

        [HttpPost("{id}/active")]
        public async Task<IActionResult> activeUnActiveStaff(int id)
        {
            var staff = await _context.Staffs.FindAsync(id);
            if (staff == null)
            {
                return NotFound(new { message = "الموظف غير موجود" });
            }

            staff.IsActive = !staff.IsActive;
            await _context.SaveChangesAsync();

            var message = staff.IsActive ? "تم تفعيل الموظف" : "تم إيقاف الموظف";

            return Ok(new
            {
                message,
                staff.Id,
                staff.IsActive
            });
        }

    }
}
