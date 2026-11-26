using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using static CaptainsController;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = AppRoles.Staff)]
[RequireModule(PermissionModules.TrainingPlans)]
public class CaptainsController : ControllerBase
{
    private readonly AppDbContext _context;
    public CaptainsController(AppDbContext context) => _context = context;

    private async Task<StaffProfile?> GetCurrentCaptainAsync()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return await _context.Staffs.FirstOrDefaultAsync(s => s.UserId == userId);
    }

    [HttpGet("me/trainees")]
    public async Task<IActionResult> GetMyTrainees()
    {
        var captain = await GetCurrentCaptainAsync();

        if (captain == null) return Forbid();
        var today = AppClock.TodayDate;

        var trainees = await _context.Trainees
            .Where(t => t.CaptainId == captain.Id)
            .Select(t => new
            {
                t.Id,
                t.FirstName,
                t.LastName,
                t.Phone,
                Goal = _context.TrainingPlans.Where(p => p.TraineeId == t.Id)
                    .OrderByDescending(p => p.Id).Select(p => p.Goal).FirstOrDefault(),
                TrainingPlan = _context.TrainingPlans.Where(p => p.TraineeId == t.Id)
                    .OrderByDescending(p => p.Id)
                    .Select(p => new { Status = p.Status.ToString(), p.StartDate, p.EndDate })
                    .FirstOrDefault(),
                NutritionPlan = _context.NutritionPlans.Where(p => p.TraineeId == t.Id)
                    .OrderByDescending(p => p.Id)
                    .Select(p => new { Status = p.Status.ToString(), p.StartDate, p.EndDate })
                    .FirstOrDefault(),
                LastAttendance = _context.Attendance.Where(a => a.TraineeId == t.Id)
                    .OrderByDescending(a => a.CheckInTime).Select(a => (DateTime?)a.CheckInTime).FirstOrDefault(),
            })
            .ToListAsync();

        return Ok(trainees);
    }
    [HttpGet("unassigned-trainees")]
    public async Task<IActionResult> GetUnassignedTrainees()
    {
        var trainees = await _context.Trainees
            .Where(t => t.CaptainId == null)
            .Select(t => new { t.Id, t.FirstName, t.LastName, t.Phone })
            .ToListAsync();
        return Ok(trainees);
    }

    [HttpPost("me/trainees/{traineeId}")]
    public async Task<IActionResult> AssignTrainee(int traineeId)
    {
        var captain = await GetCurrentCaptainAsync();
        if (captain == null) return NotFound();

        var trainee = await _context.Trainees.FindAsync(traineeId);
        if (trainee == null) return NotFound("المتدرب غير موجود");
        if (trainee.CaptainId != null) return BadRequest("المتدرب مرتبط بكابتن بالفعل");

        trainee.CaptainId = captain.Id;
        await _context.SaveChangesAsync();
        return Ok();
    }

    [HttpDelete("me/trainees/{traineeId}")]
    public async Task<IActionResult> UnassignTrainee(int traineeId)
    {
        var captain = await GetCurrentCaptainAsync();
        if (captain == null) return NotFound();

        var trainee = await _context.Trainees.FirstOrDefaultAsync(t => t.Id == traineeId && t.CaptainId == captain.Id);
        if (trainee == null) return NotFound();

        trainee.CaptainId = null;
        await _context.SaveChangesAsync();
        return Ok();
    }

    // تحقق إن المتدرب ده فعلاً تابع للكابتن الحالي قبل أي تعديل في خططه
    private async Task<Trainee?> GetOwnedTraineeAsync(int traineeId)
    {
        var captain = await GetCurrentCaptainAsync();
        if (captain == null) return null;
        return await _context.Trainees.FirstOrDefaultAsync(t => t.Id == traineeId && t.CaptainId == captain.Id);
    }

    [HttpGet("trainees/{traineeId}/training-plan")]
    public async Task<IActionResult> GetTrainingPlan(int traineeId)
    {
        if (await GetOwnedTraineeAsync(traineeId) == null) return Forbid();

        var plan = await _context.TrainingPlans
            .Include(p => p.Days).ThenInclude(d => d.Exercises)
            .Where(p => p.TraineeId == traineeId)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync();

        if (plan == null) return Ok((object?)null);

        return Ok(new
        {
            plan.Id,
            Status = plan.Status.ToString(),
            Days = plan.Days.Select(d => new
            {
                DayOfWeek = d.DayOfWeek,
                d.Title,
                Exercises = d.Exercises.Select(e => new { e.Name, e.Sets, e.Reps, e.RestSeconds })
            })
        });
    }

    public class ExerciseDto { public int? ExerciseId { get; set; } public string Name { get; set; } = ""; public int Sets { get; set; } public int Reps { get; set; } public int? RestSeconds { get; set; } }
    public class DayDto { public int DayOfWeek { get; set; } public string Title { get; set; } = ""; public List<ExerciseDto> Exercises { get; set; } = new(); }
    public class TrainingPlanDto
    {
        public string Status { get; set; } = "Draft";
        public string? Goal { get; set; }
        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public List<DayDto> Days { get; set; } = new();
        public string? SaveAsTemplateName { get; set; } // لو مبعوتة، بيتحفظ قالب كمان
    }

    [HttpPut("trainees/{traineeId}/training-plan")]
    public async Task<IActionResult> SaveTrainingPlan(int traineeId, [FromBody] TrainingPlanDto dto)
    {
        var captain = await GetCurrentCaptainAsync();
        if (await GetOwnedTraineeAsync(traineeId) == null) return Forbid();
        if (!Enum.TryParse<PlanStatus>(dto.Status, out var status)) return BadRequest("حالة غير صحيحة");

        var plan = await _context.TrainingPlans
            .Include(p => p.Days).ThenInclude(d => d.Exercises)
            .Where(p => p.TraineeId == traineeId)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync();

        if (plan == null)
        {
            plan = new TrainingPlan { TraineeId = traineeId };
            _context.TrainingPlans.Add(plan);
        }
        else
        {
            _context.TrainingPlanDays.RemoveRange(plan.Days);
            plan.Days.Clear();
        }

        plan.Status = status;
        plan.Goal = dto.Goal;
        plan.StartDate = dto.StartDate;
        plan.EndDate = dto.EndDate;
        plan.Days = dto.Days.Select(d => new TrainingPlanDay
        {
            DayOfWeek = d.DayOfWeek,
            Title = d.Title,
            Exercises = d.Exercises.Select(e => new TrainingPlanExercise
            {
                ExerciseId = e.ExerciseId,
                Name = e.Name,
                Sets = e.Sets,
                Reps = e.Reps,
                RestSeconds = e.RestSeconds
            }).ToList()
        }).ToList();

        await _context.SaveChangesAsync();

        if (!string.IsNullOrWhiteSpace(dto.SaveAsTemplateName) && captain != null)
        {
            var template = new TrainingPlanTemplate { CaptainId = captain.Id, Name = dto.SaveAsTemplateName };
            template.Days = dto.Days.Select(d => new TrainingPlanTemplateDay
            {
                DayOfWeek = d.DayOfWeek,
                Title = d.Title,
                Exercises = d.Exercises.Select(e => new TrainingPlanTemplateExercise
                {
                    ExerciseId = e.ExerciseId,
                    Name = e.Name,
                    Sets = e.Sets,
                    Reps = e.Reps,
                    RestSeconds = e.RestSeconds
                }).ToList()
            }).ToList();
            _context.TrainingPlanTemplates.Add(template);
            await _context.SaveChangesAsync();
        }

        return await GetTrainingPlan(traineeId);
    }
    [HttpGet("trainees/{traineeId}/nutrition-plan")]
    public async Task<IActionResult> GetNutritionPlan(int traineeId)
    {
        if (await GetOwnedTraineeAsync(traineeId) == null) return Forbid();

        var plan = await _context.NutritionPlans
            .Include(p => p.Meals)
            .Where(p => p.TraineeId == traineeId)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync();

        if (plan == null) return Ok((object?)null);

        return Ok(new
        {
            plan.Id,
            Status = plan.Status.ToString(),
            plan.Calories,
            plan.Protein,
            plan.Carbs,
            plan.Fat,
            Meals = plan.Meals.Select(m => new { m.Name, m.Calories, m.Description })
        });
    }

    public class MealDto { public string Name { get; set; } = ""; public int Calories { get; set; } public string Description { get; set; } = ""; }
    public class NutritionPlanDto { public string Status { get; set; } = "Draft"; public int Calories { get; set; } public int Protein { get; set; } public int Carbs { get; set; } public int Fat { get; set; } public List<MealDto> Meals { get; set; } = new(); }

    [HttpPut("trainees/{traineeId}/nutrition-plan")]
    public async Task<IActionResult> SaveNutritionPlan(int traineeId, [FromBody] NutritionPlanDto dto)
    {
        if (await GetOwnedTraineeAsync(traineeId) == null) return Forbid();
        if (!Enum.TryParse<PlanStatus>(dto.Status, out var status)) return BadRequest("حالة غير صحيحة");

        var plan = await _context.NutritionPlans
            .Include(p => p.Meals)
            .Where(p => p.TraineeId == traineeId)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync();

        if (plan == null)
        {
            plan = new NutritionPlan { TraineeId = traineeId };
            _context.NutritionPlans.Add(plan);
        }
        else
        {
            _context.NutritionMeals.RemoveRange(plan.Meals);
            plan.Meals.Clear();
        }

        plan.Status = status;
        plan.Calories = dto.Calories;
        plan.Protein = dto.Protein;
        plan.Carbs = dto.Carbs;
        plan.Fat = dto.Fat;
        plan.Meals = dto.Meals.Select(m => new NutritionMeal
        {
            Name = m.Name,
            Calories = m.Calories,
            Description = m.Description
        }).ToList();

        await _context.SaveChangesAsync();
        return await GetNutritionPlan(traineeId);
    }

    // الطول بيتكتب مرة واحدة ويتحفظ على المتدرب — بعد كده اختياري (لو اتبعت بيحدّث الطول المحفوظ)
    public class MeasurementDto { public DateOnly Date { get; set; } public decimal Weight { get; set; } public decimal? Height { get; set; } }

    [HttpPost("trainees/{traineeId}/measurements")]
    public async Task<IActionResult> AddMeasurement(int traineeId, [FromBody] MeasurementDto dto)
    {
        var trainee = await GetOwnedTraineeAsync(traineeId);
        if (trainee == null) return Forbid();
        if (dto.Weight <= 0 || dto.Weight > 400) return BadRequest("وزن غير صحيح");

        if (dto.Height is > 0)
        {
            if (dto.Height < 50 || dto.Height > 250) return BadRequest("طول غير صحيح (بالسنتيمتر)");
            trainee.Height = dto.Height;
        }
        if (trainee.Height is not > 0) return BadRequest("اكتب طول المتدرب أول مرة");

        _context.BodyMeasurements.Add(new BodyMeasurement
        {
            TraineeId = traineeId,
            Date = dto.Date,
            Weight = dto.Weight,
            Height = trainee.Height!.Value
        });
        await _context.SaveChangesAsync();
        return Ok();
    }

    [HttpGet("trainees/{traineeId}/summary")]
    public async Task<IActionResult> GetTraineeSummary(int traineeId)
    {
        var trainee = await GetOwnedTraineeAsync(traineeId);
        if (trainee == null) return Forbid();

        var latestPlan = await _context.TrainingPlans
            .Where(p => p.TraineeId == traineeId)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync();

        var measurements = await _context.BodyMeasurements
            .Where(m => m.TraineeId == traineeId)
            .OrderBy(m => m.Date)
            .ToListAsync();

        var intake = await _context.TraineeIntakes.FirstOrDefaultAsync(i => i.TraineeId == traineeId);
        return Ok(new
        {
            trainee.FirstName,
            trainee.LastName,
            trainee.Phone,
            Goal = latestPlan?.Goal,
            latestPlan?.StartDate,
            latestPlan?.EndDate,
            trainee.Height,       // لو الحقل ده مش موجود عندك في Trainee، ضيفه (decimal؟ بالسم)
            CurrentWeight = measurements.Count > 0 ? measurements.Last().Weight : (decimal?)null,
            StartWeight = measurements.Count > 0 ? measurements.First().Weight : (decimal?)null,
            trainee.GoalWeight,
            Measurements = measurements.Select(m => new { m.Date, m.Weight,m.Height }),
            IntakeGoals = intake?.Goals,
            IntakeTargetWeight = intake?.TargetWeight,
            LikedFoods = (intake?.LikedFoods ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries),
            DislikedFoods = (intake?.DislikedFoods ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries),
        });
    }

    [HttpGet("trainees/{traineeId}/measurements")]
    public async Task<IActionResult> GetMeasurements(int traineeId)
    {
        if (await GetOwnedTraineeAsync(traineeId) == null) return Forbid();
        var list = await _context.BodyMeasurements
            .Where(m => m.TraineeId == traineeId)
            .OrderBy(m => m.Date)
            .Select(m => new { m.Date, m.Weight })
            .ToListAsync();
        return Ok(list);
    }
}