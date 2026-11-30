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

        // القيم الفعلية لكل الموديولات (حتى اللي لسه ما اتحفظتش — بتظهر بقيمتها الموروثة)
        [HttpGet]
        public async Task<IActionResult> GetPermissions()
        {
            var rows = await _context.StaffTypePermissions.AsNoTracking()
                .Select(p => new { p.StaffType, p.PermissionKey, p.Value })
                .ToListAsync();

            var result = new List<object>();
            foreach (var type in new[] { StaffType.Captain, StaffType.Reception })
            {
                var name = type.ToString();
                var saved = rows.Where(r => r.StaffType == name)
                    .GroupBy(r => r.PermissionKey)
                    .ToDictionary(g => g.Key, g => g.First().Value);
                foreach (var (key, value) in PermissionDomains.Effective(saved))
                    result.Add(new { StaffType = name, PermissionKey = key, Value = value });
            }
            return Ok(result);
        }

        // كتالوج الموديولات وقيمها المسموحة (للمصفوفة في الواجهة)
        [HttpGet("catalog")]
        public IActionResult GetCatalog() =>
            Ok(PermissionDomains.AllowedValues.Select(kv => new { Key = kv.Key, Values = kv.Value }));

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
            await AuditLogger.Log(_context, User.StaffName(),
                "تعديل الصلاحيات",
                string.Join("، ", items.GroupBy(i => i.StaffType).Select(g => $"{g.Key}: {g.Count()} صلاحية")));
            return Ok(new { message = "تم حفظ الصلاحيات — الموظفين محتاجين يخرجوا ويدخلوا تاني عشان تتطبق" });
        }
    }
}
