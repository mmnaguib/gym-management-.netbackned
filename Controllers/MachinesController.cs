using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Reflection.PortableExecutable;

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
        [RequireModule(PermissionModules.StaffPermissions)]
        public async Task<IActionResult> GetMachines()
        {
            var machines = _context.Machines.AsNoTracking().ToList();
            return Ok(machines);

        }

        [HttpPost]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.StaffPermissions)]
        public async Task<IActionResult> createMachine(MachineDto dto)
        {
            var machine = new Data.Models.Machine
            {
                Name = dto.Name,
                Brand = dto.Brand,
                DateOfPurchase = dto.DateOfPurchase,
                ConditionOfDevice = dto.ConditionOfDevice,
                DateOfLastentaince = dto.DateOfLastentaince,
            };
            _context.Machines.Add(machine);
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم حفظ الجهاز", machineId = machine.Id });
        }
        [HttpPut ("{id}")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.StaffPermissions)]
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
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم تعديل الجهاز", machineId = machine.Id });
        }

        [HttpPost("{id}/maintain")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.StaffPermissions)]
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
                StaffName = User.FindFirst("fullName")?.Value,
                MaintenanceLogId = log.Id,
            };
            _context.Add(expense);

            machine.DateOfLastentaince = log.Date;

            await _context.SaveChangesAsync();

            return Ok(new { message = "تم تسجيل الصيانة بنجاح", machineId = machine.Id });
        }
    }
}
