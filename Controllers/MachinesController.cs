using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using gym.Services;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class MachinesController : ControllerBase
    {
        protected readonly AppDbContext _context;
        public MachinesController(AppDbContext context)
        {
            _context = context;
        }
        [HttpGet]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Machines)]
        public async Task<IActionResult> GetMachines()
        {
            var machines = await _context.Machines.AsNoTracking().OrderBy(m => m.Name).ToListAsync();
            return Ok(machines);
        }

        [HttpPost]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Machines)]
        public async Task<IActionResult> createMachine(MachineDto dto)
        {
            var machine = new Data.Models.Machine
            {
                Name = dto.Name,
                Brand = dto.Brand,
                DateOfPurchase = dto.DateOfPurchase,
                ConditionOfDevice = dto.ConditionOfDevice,
                DateOfLastentaince = dto.DateOfLastentaince,
                Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
                ShowOnPublicPage = dto.ShowOnPublicPage ?? true,
            };
            _context.Machines.Add(machine);
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم حفظ الجهاز", machineId = machine.Id });
        }
        [HttpPut ("{id}")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Machines)]
        public async Task<IActionResult> updateMachine(int id,MachineDto dto)
        {
            var machine = await _context.Machines.FindAsync(id);
            if(machine == null)
                return NotFound("هذا الجهاز غير موجود");
            machine.Name = dto.Name;
            machine.Brand = dto.Brand;
            machine.DateOfPurchase = dto.DateOfPurchase;
            machine.ConditionOfDevice = dto.ConditionOfDevice;
            machine.DateOfLastentaince = dto.DateOfLastentaince;
            machine.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
            if (dto.ShowOnPublicPage.HasValue) machine.ShowOnPublicPage = dto.ShowOnPublicPage.Value;
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم تعديل الجهاز", machineId = machine.Id });
        }

        private const long MaxImageBytes = 3 * 1024 * 1024;

        // POST api/Machines/{id}/image — صورة الجهاز (اختيارية) للصفحة العامة
        [HttpPost("{id:int}/image")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Machines)]
        [RequestSizeLimit(4 * 1024 * 1024)]
        public async Task<IActionResult> UploadImage(int id, IFormFile file)
        {
            var machine = await _context.Machines.FindAsync(id);
            if (machine == null) return NotFound(new { message = "الجهاز غير موجود" });
            if (file == null || file.Length == 0) return BadRequest(new { message = "اختار صورة" });
            if (file.Length > MaxImageBytes) return BadRequest(new { message = "الصورة أكبر من 3 ميجا" });

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext == ".jpeg") ext = ".jpg";
            if (!ImageValidator.Extensions.Contains(ext) || !await ImageValidator.IsImageAsync(file))
                return BadRequest(new { message = "الصورة لازم تكون JPG أو PNG أو WEBP" });

            var (folder, urlPrefix) = UploadPaths.For(HttpContext, "machines");
            var fileName = $"{id}_{Guid.NewGuid():N}{ext}";
            await using (var stream = new FileStream(Path.Combine(folder, fileName), FileMode.Create))
                await file.CopyToAsync(stream);

            var old = machine.ImageUrl;
            machine.ImageUrl = $"{urlPrefix}/{fileName}";
            await _context.SaveChangesAsync();
            DeleteImageFile(old);

            return Ok(new { imageUrl = machine.ImageUrl });
        }

        // DELETE api/Machines/{id}/image
        [HttpDelete("{id:int}/image")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Machines)]
        public async Task<IActionResult> DeleteImage(int id)
        {
            var machine = await _context.Machines.FindAsync(id);
            if (machine == null) return NotFound(new { message = "الجهاز غير موجود" });
            DeleteImageFile(machine.ImageUrl);
            machine.ImageUrl = null;
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم حذف الصورة" });
        }

        private static void DeleteImageFile(string? url)
        {
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("/uploads/")) return;
            var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"));
            var path = Path.GetFullPath(Path.Combine(root, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return; // حماية من ../
            try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); } catch { /* مش مهم */ }
        }

        [HttpPost("{id}/maintain")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Machines)]
        public async Task<IActionResult> MakeMaintenance(int id, [FromBody] MachineMaintenanceLogDto dto)
        {
            var machine = await _context.Machines.FindAsync(id);
            if (machine == null)
                return NotFound(new { message = "الجهاز غير موجود" });

            var log = new MachineMaintenanceLog
            {
                MachineId = id,
                Date = dto.Date,
                Cost = dto.Cost,
                Notes = dto.Notes,
            };
            _context.Add(log);
            await _context.SaveChangesAsync();

            var expense = new Expense
            {
                Date = log.Date,
                Category = "أجهزة ومعدات",
                Amount = log.Cost,
                Notes = $"صيانة جهاز {machine.Name}",
                StaffName = User.StaffName(),
                MaintenanceLogId = log.Id,
            };
            _context.Add(expense);

            machine.DateOfLastentaince = log.Date;

            await _context.SaveChangesAsync();

            return Ok(new { message = "تم تسجيل الصيانة بنجاح", machineId = machine.Id });
        }
    }
}
