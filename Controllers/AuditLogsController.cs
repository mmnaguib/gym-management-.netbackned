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
    [RequireModule(PermissionModules.AuditLog)]
    public class AuditLogsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        public AuditLogsController(AppDbContext context)
        {
            _context = context;
        }

        // GET api/AuditLogs?take=20 (المختصر) أو ?page=1&pageSize=50&from=&to=&staff=&search=
        [HttpGet]
        public async Task<IActionResult> GetAuditLogs(
            [FromQuery] int take = 20,
            [FromQuery] int? page = null,
            [FromQuery] int pageSize = 50,
            [FromQuery] DateOnly? from = null,
            [FromQuery] DateOnly? to = null,
            [FromQuery] string? staff = null,
            [FromQuery] string? search = null)
        {
            var q = _context.AuditLogs.AsNoTracking().AsQueryable();
            if (from != null) q = q.Where(a => a.Time >= from.Value.ToDateTime(TimeOnly.MinValue));
            if (to != null) q = q.Where(a => a.Time < to.Value.ToDateTime(TimeOnly.MinValue).AddDays(1));
            if (!string.IsNullOrWhiteSpace(staff)) q = q.Where(a => a.StaffName == staff);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                q = q.Where(a => a.Action.Contains(term) || (a.Details != null && a.Details.Contains(term)));
            }
            q = q.OrderByDescending(a => a.Time).ThenByDescending(a => a.Id);

            // الشكل القديم (آخر N عملية) — للكارت المختصر
            if (page == null)
                return Ok(await q.Take(Math.Clamp(take, 1, 500))
                    .Select(a => new { a.Id, a.StaffName, a.Action, a.Details, a.Time })
                    .ToListAsync());

            pageSize = Math.Clamp(pageSize, 10, 200);
            var p = Math.Max(1, page.Value);
            var total = await q.CountAsync();
            var items = await q.Skip((p - 1) * pageSize).Take(pageSize)
                .Select(a => new { a.Id, a.StaffName, a.Action, a.Details, a.Time })
                .ToListAsync();
            var staffNames = await _context.AuditLogs.AsNoTracking()
                .Select(a => a.StaffName).Distinct().OrderBy(n => n).ToListAsync();

            return Ok(new { Total = total, Page = p, PageSize = pageSize, Items = items, Staff = staffNames });
        }
    }
}
