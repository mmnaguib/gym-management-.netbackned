using gym.Data;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Staff")]
[RequireModule(PermissionModules.TrainingPlans)]
public class TemplatesController : ControllerBase
{
    private readonly AppDbContext _context;
    public TemplatesController(AppDbContext context) => _context = context;

    private int? CaptainId()
    {
        var raw = User.FindFirst("profileId")?.Value;
        return int.TryParse(raw, out var id) ? id : (int?)null;
    }

    [HttpGet]
    public async Task<IActionResult> GetTemplates()
    {
        var captainId = CaptainId();
        var templates = await _context.TrainingPlanTemplates
            .Include(t => t.Days).ThenInclude(d => d.Exercises)
            .Where(t => t.CaptainId == captainId)
            .Select(t => new
            {
                t.Id,
                t.Name,
                Days = t.Days.Select(d => new
                {
                    d.DayOfWeek,
                    d.Title,
                    Exercises = d.Exercises.Select(e => new { e.ExerciseId, e.Name, e.Sets, e.Reps, e.RestSeconds })
                })
            })
            .ToListAsync();
        return Ok(templates);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var captainId = CaptainId();
        var template = await _context.TrainingPlanTemplates.FirstOrDefaultAsync(t => t.Id == id && t.CaptainId == captainId);
        if (template == null) return NotFound();
        _context.TrainingPlanTemplates.Remove(template);
        await _context.SaveChangesAsync();
        return Ok();
    }
}