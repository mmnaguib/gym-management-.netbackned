using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ClosedXML.Excel;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [RequireModule(PermissionModules.Trainees)]
    public class TraineesController : ControllerBase
    {
        protected readonly AppDbContext _context;
        protected IWhatsAppService _whatsAppService;
        protected ILogger<TraineesController> _logger;
        private readonly UserManager<ApplicationUser> _userManager;

        private async Task<Trainee?> GetCurrentProfile()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);

            if (string.IsNullOrWhiteSpace(userId))
                return null;

            return await _context.Trainees.FirstOrDefaultAsync(t => t.UserId == userId);
        }

        private async Task<int?> GetCurrentTraineeId()
        {
            var trainee = await GetCurrentProfile();
            return trainee?.Id;
        }
        public TraineesController(AppDbContext context, UserManager<ApplicationUser> userManager, IWhatsAppService whatsAppService, ILogger<TraineesController> logger)
        {
            _context = context;
            _userManager = userManager;
            _whatsAppService = whatsAppService;
            _logger = logger;
        }

        // Members = OwnOnly => الكابتن يشوف المتدربين المرتبطين بيه بس
        private bool RestrictToOwnTrainees =>
            User.GetModulePermission(PermissionModules.Trainees) == ModulePermissions.OwnOnly;

        private int? CurrentStaffProfileId =>
            int.TryParse(User.FindFirstValue("profileId"), out var id) ? id : null;

        private IQueryable<Trainee> VisibleTrainees()
        {
            if (!RestrictToOwnTrainees) return _context.Trainees;
            var staffId = CurrentStaffProfileId;
            return _context.Trainees.Where(t => staffId != null && t.CaptainId == staffId);
        }
        private async Task<string> GenerateCardNumberAsync()
        {
            var prefix = AppClock.Now.ToString("yy");
            var existing = await _context.Trainees
                .Where(t => t.CardNumber != null && t.CardNumber.StartsWith(prefix) && t.CardNumber.Length >= 6)
                .Select(t => t.CardNumber!)
                .ToListAsync();

            var maxSeq = existing
                .Select(c => int.TryParse(c.Substring(prefix.Length), out var n) ? n : 0)
                .DefaultIfEmpty(0)
                .Max();

            // نتأكد إنه مش مستخدم كـ كارت ولا كاسم مستخدم (لموظف مثلًا)
            for (var seq = maxSeq + 1; ; seq++)
            {
                var candidate = prefix + seq.ToString("D4");
                var taken = await _context.Trainees.AnyAsync(t => t.CardNumber == candidate)
                            || await _userManager.FindByNameAsync(candidate) != null;
                if (!taken) return candidate;
            }
        }

        // GET api/Trainees/next-card-number — للعرض في فورم التسجيل
        [HttpGet("next-card-number")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.NewTrainee, PermissionModules.Trainees)]
        public async Task<IActionResult> GetNextCardNumber() =>
            Ok(new { cardNumber = await GenerateCardNumberAsync() });

        [HttpPost("{id:int}/card-number")]
        [Authorize(Roles = AppRoles.Staff)]
        public async Task<IActionResult> AssignCardNumber(int id)
        {
            var trainee = await VisibleTrainees().FirstOrDefaultAsync(t => t.Id == id);
            if (trainee == null) return NotFound(new { message = "العضو غير موجود" });
            if (!string.IsNullOrWhiteSpace(trainee.CardNumber))
                return BadRequest(new { message = "العضو عنده رقم كارت بالفعل" });

            trainee.CardNumber = await GenerateCardNumberAsync();
            await _context.SaveChangesAsync();
            return Ok(new { trainee.CardNumber });
        }

        // القائمة بتستخدم في لوحة التحكم والمدفوعات والاشتراكات كمان
        [HttpGet]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Trainees, PermissionModules.Payments, PermissionModules.Plans, PermissionModules.Dashboard)]
        public async Task<IActionResult> GetTrainees()
        {
            var trainees = await VisibleTrainees()
                .Include(t => t.Parent)
                .Include(t => t.Subscriptions)
                    .ThenInclude(s => s.Payments)
                .Select(t => new
                {
                    t.Id,
                    t.FirstName,
                    t.LastName,
                    t.Phone,
                    t.CardNumber,
                    t.PhotoUrl,
                    t.BirthDate,
                    Parent = t.Parent == null ? null : new
                    {
                        t.Parent.Id,
                        t.Parent.FirstName,
                        t.Parent.LastName,
                        t.Parent.Phone
                    },
                    Subscriptions = t.Subscriptions.Select(s => new
                    {
                        s.Id,
                        s.PlanId,
                        s.StartDate,
                        s.EndDate,
                        s.Price,
                        s.TotalSessions,
                        Payments = s.Payments.Select(p => new
                        {
                            p.Id,
                            p.Amount,
                            p.RemainingBalance
                        })
                    })
                })
                .ToListAsync();

            return Ok(trainees);
        }
        [HttpGet("{id}")]
        [Authorize(Roles = AppRoles.Staff)]
        public async Task<IActionResult> GetTrainee(int id)
        {
            var trainee = await VisibleTrainees()
                .Include(t => t.Parent)
                .Include(t => t.Subscriptions)
                    .ThenInclude(s => s.Plan)
                .Include(t => t.Subscriptions)
                    .ThenInclude(s => s.Payments)
                .Where(t => t.Id == id)
                .Select(t => new
                {
                    t.Id,
                    t.FirstName,
                    t.LastName,
                    t.Phone,
                    t.CardNumber,
                    t.PhotoUrl,
                    t.BirthDate,
                    Parent = t.Parent == null ? null : new
                    {
                        t.Parent.Id,
                        t.Parent.FirstName,
                        t.Parent.LastName,
                        t.Parent.Phone
                    },
                    Subscriptions = t.Subscriptions
                        .OrderByDescending(s => s.StartDate)
                        .Select(s => new
                        {
                            s.Id,
                            s.PlanId,
                            PlanName = s.Plan.Name,
                            s.StartDate,
                            s.EndDate,
                            s.Price,
                            s.TotalSessions,
                            FreezeDaysAllowed = s.Plan.FreezeDaysAllowed,
                            Freezes = s.Freezes
                                .Where(f => f.Days > 0)
                                .OrderByDescending(f => f.StartDate)
                                .Select(f => new { f.Id, f.StartDate, f.EndDate, f.Days, f.Reason, f.StaffName }),
                            Payments = s.Payments
                                .OrderByDescending(p => p.Date)
                                .Select(p => new
                                {
                                    p.Id,
                                    p.Date,
                                    p.Amount,
                                    p.PaymentMethod,
                                    p.Notes,
                                    p.StaffName,
                                    p.RemainingBalance
                                })
                        })
                })
                .FirstOrDefaultAsync();

            if (trainee == null) return NotFound();
            return Ok(trainee);
        }
        [HttpPost]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.NewTrainee)]
        public async Task<IActionResult> CreateTrainee([FromBody] CreateTraineeDto dto)
        {
            var today = AppClock.TodayDate;
            if (dto.BirthDate > today)
                return BadRequest(new { message = "تاريخ الميلاد غير صحيح" });

            var age = today.Year - dto.BirthDate.Year;
            if (dto.BirthDate > today.AddYears(-age)) age--;
            var isMinor = age < 18;

            var cardNumber = dto.CardNumber?.Trim();
            if (string.IsNullOrWhiteSpace(cardNumber)) cardNumber = null;

            if (isMinor)
            {
                if (dto.ParentId == null)
                    return BadRequest(new { message = "القاصر لازم يكون له ولي أمر" });

                if (!await _context.Parents.AnyAsync(p => p.Id == dto.ParentId))
                    return BadRequest(new { message = "ولي الأمر غير موجود" });
            }

            if (cardNumber == null)
                cardNumber = await GenerateCardNumberAsync();
            else if (await _context.Trainees.AnyAsync(t => t.CardNumber == cardNumber))
                return Conflict(new { message = "رقم الكارت مستخدم بالفعل" });

            await using var tx = await _context.Database.BeginTransactionAsync();

            string? userId = null;
            string? tempPassword = null;

            if (!isMinor)
            {
                tempPassword = PasswordHelper.GenerateTemp();
                var user = new ApplicationUser
                {
                    UserName = cardNumber,
                    PhoneNumber = dto.Phone,
                    MustChangePassword = true,
                    Email = $"{cardNumber}@gmail.com"
                };

                var result = await _userManager.CreateAsync(user, tempPassword);
                if (!result.Succeeded)
                    return BadRequest(new { message = string.Join(", ", result.Errors.Select(e => e.Description)) });

                var roleResult = await _userManager.AddToRoleAsync(user, AppRoles.Trainee);
                if (!roleResult.Succeeded)
                    return BadRequest(new { message = "تعذر إسناد الدور" });

                userId = user.Id;
            }

            var fullName = $"{dto.FirstName.Trim()} {dto.LastName.Trim()}".Trim();

            var trainee = new Trainee
            {
                UserId = userId,
                FirstName = dto.FirstName.Trim(),
                LastName = dto.LastName.Trim(),
                Phone = dto.Phone,
                CardNumber = cardNumber,
                BirthDate = dto.BirthDate,
                Gender = dto.Gender,
                Address = string.IsNullOrWhiteSpace(dto.Address) ? null : dto.Address.Trim(),
                ParentId = dto.ParentId
            };

            _context.Trainees.Add(trainee);
            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            // إرسال رسالة الترحيب بعد تأكيد الحفظ في قاعدة البيانات
            var whatsAppSent = false;
            if (!string.IsNullOrWhiteSpace(dto.Phone))
            {
                try
                {
                    // البوابة لو بطيئة ما تعطلش التسجيل (الـ HttpClient عليه timeout 15 ثانية)
                    whatsAppSent = await _whatsAppService.SendWelcomeMessageAsync(
                        phoneNumber: dto.Phone,
                        fullName: fullName,
                        cardNumber: cardNumber,
                        isMinor: isMinor,
                        tempPassword: tempPassword);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "فشل إرسال رسالة واتساب للمتدرب رقم الكارت {CardNumber}", cardNumber);
                }
            }

            return Ok(new
            {
                TraineeId = trainee.Id,
                message = "تم تسجيل المتدرب",
                cardNumber,
                userName = isMinor ? null : cardNumber,
                tempPassword,
                whatsAppSent
            });
        }
        // البحث بيستخدم في تسجيل الحضور اليدوي كمان
        // ===================== صورة العضو =====================
        private static readonly string[] PhotoExtensions = { ".jpg", ".jpeg", ".png", ".webp" };
        private const long MaxPhotoBytes = 3 * 1024 * 1024;

        private static void DeletePhotoFile(string? url)
        {
            // نمسح بس الصور اللي إحنا رافعينها في uploads/members (أو uploads/{gym}/members)
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("/uploads/") || !url.Contains("/members/")) return;
            var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"));
            var path = Path.GetFullPath(Path.Combine(root, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return; // حماية من ../
            try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); } catch { /* مش مهم */ }
        }

        // POST api/Trainees/{id}/photo — رفع صورة أو صورة من الكاميرا
        [HttpPost("{id:int}/photo")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Trainees, PermissionModules.NewTrainee)]
        [RequestSizeLimit(4 * 1024 * 1024)]
        public async Task<IActionResult> UploadPhoto(int id, IFormFile file)
        {
            var trainee = await VisibleTrainees().FirstOrDefaultAsync(t => t.Id == id);
            if (trainee == null) return NotFound(new { message = "العضو غير موجود" });
            if (file == null || file.Length == 0) return BadRequest(new { message = "اختار صورة" });
            if (file.Length > MaxPhotoBytes) return BadRequest(new { message = "الصورة أكبر من 3 ميجا" });

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (string.IsNullOrEmpty(ext) && file.ContentType == "image/jpeg") ext = ".jpg";
            if (!PhotoExtensions.Contains(ext) || !file.ContentType.StartsWith("image/")
                || !await gym.Services.ImageValidator.IsImageAsync(file))
                return BadRequest(new { message = "الصورة لازم تكون JPG أو PNG أو WEBP" });

            var (folder, urlPrefix) = gym.Services.UploadPaths.For(HttpContext, "members");
            var fileName = $"{id}_{Guid.NewGuid():N}{ext}";
            await using (var stream = new FileStream(Path.Combine(folder, fileName), FileMode.Create))
                await file.CopyToAsync(stream);

            var old = trainee.PhotoUrl;
            trainee.PhotoUrl = $"{urlPrefix}/{fileName}";
            await _context.SaveChangesAsync();
            DeletePhotoFile(old);

            return Ok(new { photoUrl = trainee.PhotoUrl });
        }

        // DELETE api/Trainees/{id}/photo
        [HttpDelete("{id:int}/photo")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Trainees, PermissionModules.NewTrainee)]
        public async Task<IActionResult> DeletePhoto(int id)
        {
            var trainee = await VisibleTrainees().FirstOrDefaultAsync(t => t.Id == id);
            if (trainee == null) return NotFound(new { message = "العضو غير موجود" });
            DeletePhotoFile(trainee.PhotoUrl);
            trainee.PhotoUrl = null;
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم حذف الصورة" });
        }

        [HttpGet("search")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Trainees, PermissionModules.Attendance, PermissionModules.Payments)]
        public async Task<IActionResult> Search([FromQuery] string q)
        {
            if (string.IsNullOrWhiteSpace(q)) return Ok(Array.Empty<object>());

            return Ok(await _context.Trainees
                .Where(t => t.FirstName.Contains(q) || t.LastName.Contains(q) || (t.Phone != null && t.Phone.Contains(q)))
                .Take(8)
                .Select(t => new { t.Id, t.FirstName, t.LastName, t.Phone, t.CardNumber, t.PhotoUrl })
                .ToListAsync());
        }

        [HttpGet("me")]
        [Authorize(Roles = AppRoles.Trainee)]
        [SkipModuleCheck]
        public async Task<IActionResult> GetMyProfile()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);
            var trainee = await _context.Trainees
                .Include(t => t.Subscriptions).ThenInclude(s => s.Plan)
                .Include(t => t.Subscriptions).ThenInclude(s => s.Payments)
                .FirstOrDefaultAsync(t => t.UserId == userId);
            if (trainee == null) return NotFound();

            var today = AppClock.TodayDate;
            var completedIds = await _context.CompletedExercises
    .Where(c => c.TraineeId == trainee.Id && c.Date == today)
    .Select(c => c.TrainingPlanExerciseId)
    .ToListAsync();
            var currentSub = trainee.Subscriptions.OrderByDescending(s => s.StartDate)
                .FirstOrDefault(s => s.EndDate >= today) ?? trainee.Subscriptions.OrderByDescending(s => s.StartDate).FirstOrDefault();

            var monthStart = new DateTime(today.Year, today.Month, 1);
            var attendanceThisMonth = await _context.Attendance
                .CountAsync(a => a.TraineeId == trainee.Id && a.CheckInTime >= monthStart);

            TrainingPlan? trainingPlan = null;
            NutritionPlan? nutritionPlan = null;
            if (trainee.CaptainId != null)
            {
                trainingPlan = await _context.TrainingPlans
                    .Include(p => p.Days).ThenInclude(d => d.Exercises)
                    .Where(p => p.TraineeId == trainee.Id && p.Status == PlanStatus.Published)
                    .OrderByDescending(p => p.Id)
                    .FirstOrDefaultAsync();

                nutritionPlan = await _context.NutritionPlans
                    .Include(p => p.Meals)
                    .Where(p => p.TraineeId == trainee.Id && p.Status == PlanStatus.Published)
                    .OrderByDescending(p => p.Id)
                    .FirstOrDefaultAsync();
            }

            var measurements = await _context.BodyMeasurements
                .Where(m => m.TraineeId == trainee.Id)
                .OrderBy(m => m.Date)
                .ToListAsync();

            var recentPayments = trainee.Subscriptions
                .SelectMany(s => s.Payments.Select(p => new { PlanName = s.Plan!.Name, p.Date, p.Amount }))
                .OrderByDescending(p => p.Date)
                .Take(5)
                .ToList();

            return Ok(new
            {
                trainee.FirstName,
                trainee.LastName,
                trainee.CardNumber,
                trainee.PhotoUrl,
                FrozenUntil = currentSub == null ? null
                    : await _context.SubscriptionFreezes
                        .Where(f => f.SubscriptionId == currentSub.Id && f.Days > 0 && f.StartDate <= today && f.EndDate >= today)
                        .Select(f => (DateOnly?)f.EndDate)
                        .FirstOrDefaultAsync(),
                Subscription = currentSub == null ? null : (object)new
                {
                    PlanName = currentSub.Plan!.Name,
                    currentSub.StartDate,
                    currentSub.EndDate,
                    DaysLeft = Math.Max(0, (currentSub.EndDate.ToDateTime(TimeOnly.MinValue) - AppClock.Today).Days),
                    TotalDays = (currentSub.EndDate.ToDateTime(TimeOnly.MinValue) - currentSub.StartDate.ToDateTime(TimeOnly.MinValue)).Days,
                    Remaining = currentSub.Price - currentSub.Payments.Sum(p => p.Amount - p.RefundedAmount)
                },
                AttendanceThisMonth = attendanceThisMonth,
                HasCaptain = trainee.CaptainId != null,
NeedsIntake = trainee.CaptainId != null && !await _context.TraineeIntakes.AnyAsync(i => i.TraineeId == trainee.Id),
TrainingPlan = trainingPlan == null ? null : (object)new
{
    Days = trainingPlan.Days.Select(d => new
    {
        DayOfWeek = (int)d.DayOfWeek,
        d.Title,
        Exercises = d.Exercises.Select(e => new { e.Id, e.Name, e.Sets, e.Reps, e.RestSeconds, CompletedToday = completedIds.Contains(e.Id) })
    })
},
                NutritionPlan = nutritionPlan == null ? null : (object)new
                {
                    nutritionPlan.Calories,
                    nutritionPlan.Protein,
                    nutritionPlan.Carbs,
                    nutritionPlan.Fat,
                    Meals = nutritionPlan.Meals.Select(m => new { m.Name, m.Calories, m.Description })
                },
                Progress = measurements.Count == 0 ? null : (object)new
                {
                    CurrentWeight = measurements.Last().Weight,
                    StartWeight = measurements.First().Weight,
                    trainee.GoalWeight
                },
                RecentPayments = recentPayments
            });
        }
        // endpoints المتدرب نفسه: المتدرب ملوش صلاحيات موديولات، فلازم SkipModuleCheck
        [HttpGet("available-captains")]
        [Authorize(Roles = AppRoles.Trainee)]
        [SkipModuleCheck]
        public async Task<IActionResult> GetAvailableCaptains()
        {
            var captains = await _context.Staffs
                .Where(s => s.Type == StaffType.Captain && s.IsActive)
                .Select(s => new
                {
                    s.Id,
                    s.FirstName,
                    s.LastName,
                    s.Bio,
                    TraineeCount = _context.Trainees.Count(t => t.CaptainId == s.Id)
                })
                .ToListAsync();
            return Ok(captains);
        }
        public class IntakeDto
        {
            public decimal? TargetWeight { get; set; }
            public string? PrimaryGoal { get; set; }
            public string? ExperienceLevel { get; set; }
            public int? WorkoutDaysPerWeek { get; set; }
            public string? Goals { get; set; }

            public string? Injuries { get; set; }
            public string? ActivityLevel { get; set; }
            public decimal? SleepHours { get; set; }

            public int? MealsPerDay { get; set; }
            public string? FoodAllergies { get; set; }
            public List<string> LikedFoods { get; set; } = new();
            public List<string> DislikedFoods { get; set; } = new();
        }
        [HttpPost("me/choose-captain/{captainId}")]
        [Authorize(Roles = AppRoles.Trainee)]
        [SkipModuleCheck]
        public async Task<IActionResult> ChooseCaptain(int captainId)
        {
            var traineeId = await GetCurrentTraineeId();
            if (traineeId == null) return Forbid();

            var trainee = await _context.Trainees.FindAsync(traineeId.Value);
            if (trainee == null) return NotFound();
            if (trainee.CaptainId != null) return BadRequest("عندك كابتن بالفعل. تواصل مع الإدارة لتغييره.");

            var ok = await _context.Staffs.AnyAsync(s => s.Id == captainId && s.Type == StaffType.Captain && s.IsActive);
            if (!ok) return NotFound("الكابتن غير موجود");

            trainee.CaptainId = captainId;
            await _context.SaveChangesAsync();
            return Ok();
        }

        [HttpGet("me/intake")]
        [Authorize(Roles = AppRoles.Trainee)]
        [SkipModuleCheck]
        public async Task<IActionResult> GetIntake()
        {
            var traineeId = await GetCurrentTraineeId();
            if (traineeId == null) return Forbid();

            var intake = await _context.TraineeIntakes.FirstOrDefaultAsync(i => i.TraineeId == traineeId.Value);
            if (intake == null) return Ok((object?)null);

            return Ok(new
            {
                intake.TargetWeight,
                intake.PrimaryGoal,
                intake.ExperienceLevel,
                intake.WorkoutDaysPerWeek,
                intake.Goals,
                intake.Injuries,
                intake.ActivityLevel,
                intake.SleepHours,
                intake.MealsPerDay,
                intake.FoodAllergies,
                LikedFoods = (intake.LikedFoods ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries),
                DislikedFoods = (intake.DislikedFoods ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries),
            });
        }
        [HttpPost("me/intake")]
        [Authorize(Roles = AppRoles.Trainee)]
        [SkipModuleCheck]
        public async Task<IActionResult> SubmitIntake([FromBody] IntakeDto dto)
        {
            var traineeId = await GetCurrentTraineeId();
            if (traineeId == null) return Forbid();

            var intake = await _context.TraineeIntakes.FirstOrDefaultAsync(i => i.TraineeId == traineeId.Value);
            if (intake == null)
            {
                intake = new TraineeIntake { TraineeId = traineeId.Value };
                _context.TraineeIntakes.Add(intake);
            }

            intake.TargetWeight = dto.TargetWeight;
            intake.PrimaryGoal = dto.PrimaryGoal;
            intake.ExperienceLevel = dto.ExperienceLevel;
            intake.WorkoutDaysPerWeek = dto.WorkoutDaysPerWeek;
            intake.Goals = dto.Goals;

            intake.Injuries = dto.Injuries;
            intake.ActivityLevel = dto.ActivityLevel;
            intake.SleepHours = dto.SleepHours;

            intake.MealsPerDay = dto.MealsPerDay;
            intake.FoodAllergies = dto.FoodAllergies;
            intake.LikedFoods = string.Join(",", dto.LikedFoods);
            intake.DislikedFoods = string.Join(",", dto.DislikedFoods);
            intake.CompletedAt = AppClock.Now;

            await _context.SaveChangesAsync();
            return Ok();
        }
        [HttpPost("me/exercises/{exerciseId}/complete")]
        [SkipAudit]
        [Authorize(Roles = AppRoles.Trainee)]
        [SkipModuleCheck]
        public async Task<IActionResult> ToggleExerciseComplete(int exerciseId)
        {
            var traineeId = await GetCurrentTraineeId();
            if (traineeId == null) return Forbid();

            // التمرين لازم يكون من خطة المتدرب المنشورة، مش أي Id
            var belongsToMe = await _context.TrainingPlans
                .Where(p => p.TraineeId == traineeId.Value && p.Status == PlanStatus.Published)
                .SelectMany(p => p.Days)
                .SelectMany(d => d.Exercises)
                .AnyAsync(e => e.Id == exerciseId);
            if (!belongsToMe) return NotFound(new { message = "التمرين غير موجود في خطتك" });

            var today = AppClock.TodayDate;

            var existing = await _context.CompletedExercises.FirstOrDefaultAsync(c =>
                c.TraineeId == traineeId.Value && c.TrainingPlanExerciseId == exerciseId && c.Date == today);

            bool nowCompleted;
            if (existing != null)
            {
                _context.CompletedExercises.Remove(existing);
                nowCompleted = false;
            }
            else
            {
                _context.CompletedExercises.Add(new CompletedExercise
                {
                    TraineeId = traineeId.Value,
                    TrainingPlanExerciseId = exerciseId,
                    Date = today
                });
                nowCompleted = true;
            }

            await _context.SaveChangesAsync();
            return Ok(new { completed = nowCompleted });
        }
        
    }
}
