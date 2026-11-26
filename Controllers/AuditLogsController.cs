using gym.Data;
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
    public class AuditLogsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        public AuditLogsController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> GetAuditLogs([FromQuery] int take = 20) =>
    Ok(await _context.AuditLogs
        .OrderByDescending(a => a.Time)
        .Take(take)
        .Select(a => new { a.Id, a.StaffName, a.Action, a.Details, a.Time })
        .ToListAsync());
    }
}
