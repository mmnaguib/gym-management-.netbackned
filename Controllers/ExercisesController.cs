using gym.Data;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Staff")]
[RequireModule(PermissionModules.ExerciseLibrary)]
public class ExercisesController : ControllerBase
{
    private readonly AppDbContext _context;
    public ExercisesController(AppDbContext context) => _context = context;

    private int? CaptainId()
    {
        var raw = User.FindFirst("profileId")?.Value;
        return int.TryParse(raw, out var id) ? id : (int?)null;
    }

    // القائمة بتستخدم كمان في اختيار التمارين جوه خطة التدريب — الإضافة/التعديل/الحذف لمكتبة التمارين بس
    [HttpGet]
    [RequireModule(PermissionModules.ExerciseLibrary, PermissionModules.TrainingPlans)]
    public async Task<IActionResult> GetExercises([FromQuery] string? muscleGroup, [FromQuery] string? search)
    {
        var q = _context.Exercises.AsQueryable();
        if (!string.IsNullOrWhiteSpace(muscleGroup) && muscleGroup != "الكل")
            q = q.Where(e => e.MuscleGroup == muscleGroup);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(e => e.Name.Contains(search));

        var list = await q.OrderByDescending(e => e.Id).ToListAsync();
        return Ok(list);
    }

    public class ExerciseDto
    {
        public string Name { get; set; } = "";
        public string MuscleGroup { get; set; } = "";
        public string Level { get; set; } = "";
        public string? Equipment { get; set; }
        public string? VideoUrl { get; set; }
        public string? Notes { get; set; }
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ExerciseDto dto)
    {
        var captainId = CaptainId();
        if (captainId == null) return Forbid();
        if (string.IsNullOrWhiteSpace(dto.Name)) return BadRequest("اكتب اسم التمرين");

        var exercise = new Exercise
        {
            Name = dto.Name,
            MuscleGroup = dto.MuscleGroup,
            Level = dto.Level,
            Equipment = dto.Equipment,
            VideoUrl = dto.VideoUrl,
            Notes = dto.Notes,
            CreatedByCaptainId = captainId.Value
        };
        _context.Exercises.Add(exercise);
        await _context.SaveChangesAsync();
        return Ok(exercise);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] ExerciseDto dto)
    {
        var exercise = await _context.Exercises.FindAsync(id);
        if (exercise == null) return NotFound();

        exercise.Name = dto.Name;
        exercise.MuscleGroup = dto.MuscleGroup;
        exercise.Level = dto.Level;
        exercise.Equipment = dto.Equipment;
        exercise.VideoUrl = dto.VideoUrl;
        exercise.Notes = dto.Notes;
        await _context.SaveChangesAsync();
        return Ok(exercise);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var exercise = await _context.Exercises.FindAsync(id);
        if (exercise == null) return NotFound();
        _context.Exercises.Remove(exercise);
        await _context.SaveChangesAsync();
        return Ok();
    }
}