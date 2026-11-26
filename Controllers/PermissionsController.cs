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
    [RequireModule(PermissionModules.StaffPermissions)]
    public class PermissionsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        public PermissionsController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> GetPermissions() =>
            Ok(await _context.StaffTypePermissions
                .Select(p => new { p.StaffType, p.PermissionKey, p.Value })
                .ToListAsync());

        [HttpPut]
        public async Task<IActionResult> UpdatePermissions(List<PermissionDto> items)
        {
            foreach (var item in items)
            {
                if (!Enum.TryParse<StaffType>(item.StaffType, out var staffType) || !Enum.IsDefined(staffType))
                    return BadRequest($"نوع موظف غير معروف: {item.StaffType}");

                if (staffType == StaffType.Manager)
                    return BadRequest("صلاحيات المدير ثابتة ولا يمكن تعديلها");

                if (!PermissionDomains.AllowedValues.TryGetValue(item.PermissionKey, out var allowed))
                    return BadRequest($"صلاحية غير معروفة: {item.PermissionKey}");

                if (!allowed.Contains(item.Value))
                    return BadRequest($"قيمة غير صحيحة لصلاحية {item.PermissionKey}");

                var existing = await _context.StaffTypePermissions
                    .FirstOrDefaultAsync(p => p.StaffType == item.StaffType && p.PermissionKey == item.PermissionKey);

                if (existing == null)
                    _context.StaffTypePermissions.Add(new StaffTypePermission
                    {
                        StaffType = item.StaffType,
                        PermissionKey = item.PermissionKey,
                        Value = item.Value
                    });
                else
                    existing.Value = item.Value;
            }

            await _context.SaveChangesAsync();
            return NoContent();
        }
    }
}
