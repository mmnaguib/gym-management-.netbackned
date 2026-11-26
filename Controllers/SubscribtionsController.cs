using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    // العرض والتجديد مسموحين لـ Allowed و ViewRenew
    [RequireModule(PermissionModules.Plans)]
    public class SubscribtionsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        public SubscribtionsController(AppDbContext context)
        {
            _context = context;
        }


        [HttpGet]
        public async Task<IActionResult> getSubscriptions()
        {
            var today = AppClock.TodayDate;
            // نفس حقول الجدول القديمة + اسم الباقة والعضو وحالة التجميد
            var subscriptions = await _context.Subscriptions.AsNoTracking()
                .OrderByDescending(s => s.StartDate)
                .Select(s => new
                {
                    s.Id,
                    s.TraineeId,
                    s.PlanId,
                    s.StartDate,
                    s.EndDate,
                    s.Price,
                    s.TotalSessions,
                    s.RemainingSessions,
                    UsedSessions = s.TotalSessions != null && s.RemainingSessions != null
                        ? s.TotalSessions.Value - s.RemainingSessions.Value
                        : 0,
                    PlanName = s.Plan.Name,
                    TraineeName = s.Trainee.FirstName + " " + s.Trainee.LastName,
                    // تجميد شغال النهاردة (أو جاي قريب)
                    ActiveFreeze = s.Freezes
                        .Where(f => f.Days > 0 && f.EndDate >= today)
                        .OrderBy(f => f.StartDate)
                        .Select(f => new { f.Id, f.StartDate, f.EndDate })
                        .FirstOrDefault(),
                })
                .ToListAsync();

            return Ok(subscriptions.Select(s => new
            {
                s.Id,
                s.TraineeId,
                s.PlanId,
                s.StartDate,
                s.EndDate,
                s.Price,
                s.TotalSessions,
                s.RemainingSessions,
                s.UsedSessions,
                s.PlanName,
                s.TraineeName,
                Frozen = s.ActiveFreeze != null && s.ActiveFreeze.StartDate <= today,
                FreezeUpcoming = s.ActiveFreeze != null && s.ActiveFreeze.StartDate > today,
                FrozenUntil = s.ActiveFreeze?.EndDate,
            }));
        }
        private static readonly string[] AllowedMethods = { "Cash", "Visa", "VodafoneCash", "Transfer" };

        // مدة الاشتراك بالشهور الفعلية (نفس الطريقة في الإنشاء والتجديد)
        private static DateOnly CalcEndDate(DateOnly start, Plan plan) =>
            start.AddMonths(plan.DurationInMonths > 0 ? plan.DurationInMonths : 1);

        private string StaffName =>
            User.FindFirst("fullName")?.Value is { Length: > 0 } full ? full : User.FindFirst("name")?.Value ?? "";

        // المتدربين اللي محتاجين تجديد: قربوا يخلصوا أو خلصوا ومجددوش
        // days: كام يوم قدام (الافتراضي من الإعدادات)، expiredDays: نرجع لورا كام يوم للي خلصوا
        [HttpGet("renewals")]
        [RequireModule(PermissionModules.Plans, PermissionModules.Trainees, PermissionModules.Dashboard)]
        public async Task<IActionResult> GetRenewals([FromQuery] int? days, [FromQuery] int expiredDays = 30)
        {
            var ahead = days ?? await GymQueries.GetReminderDaysAsync(_context);
            ahead = Math.Clamp(ahead, 0, 90);
            expiredDays = Math.Clamp(expiredDays, 0, 365);
            return Ok(await GymQueries.GetRenewalsAsync(_context, ahead, expiredDays));
        }

        // إنشاء اشتراك: من شاشة تسجيل عميل جديد، أو لمن عنده صلاحية كاملة على الباقات
        [HttpPost]
        [RequireModule(PermissionModules.NewTrainee, PermissionModules.Plans, FullAccess = true)]
        public async Task<IActionResult> CreateSubscription([FromBody] CreateSubscriptionDto dto)
        {
            int? shiftId = null;
            if (dto.InitialPayment > 0)
            {
                var (openShiftId, shiftError) = await ShiftQueries.ResolveForMoneyAsync(_context, User);
                if (shiftError != null) return shiftError;
                shiftId = openShiftId;
            }


            var trainee = await _context.Trainees.FindAsync(dto.TraineeId);
            if (trainee == null) return NotFound("Trainee not found");

            var plan = await _context.Plans.FindAsync(dto.PlanId);
            if (plan == null) return NotFound("Plan not found");

            // السعر المتفق عليه: سعر الباقة أو سعر بخصم (مايزيدش عن سعر الباقة)
            var price = dto.DiscountedPrice ?? plan.Price;
            if (price < 0 || price > plan.Price)
                return BadRequest("السعر غير صحيح");

            if (dto.InitialPayment > price)
                return BadRequest($"المبلغ المدفوع أكبر من سعر الاشتراك ({price})");

            if (dto.InitialPayment > 0 && !AllowedMethods.Contains(dto.PaymentMethod ?? ""))
                return BadRequest("طريقة الدفع غير صحيحة");

            var start = dto.StartDate ?? AppClock.TodayDate;

            var subscription = new Subscription
            {
                TraineeId = trainee.Id,
                PlanId = plan.Id,
                StartDate = start,
                EndDate = CalcEndDate(start, plan),
                TotalSessions = plan.TotalSessions,          // عدّل/شيل حسب الموديل
                RemainingSessions = plan.TotalSessions,
                Price = price
            };

            if (dto.InitialPayment > 0)
            {
                subscription.Payments.Add(new Payment
                {
                    CashShiftId = shiftId,
                    Date = AppClock.Now,
                    TraineeId = trainee.Id,
                    Amount = dto.InitialPayment,
                    PaymentMethod = dto.PaymentMethod!,
                    Notes = dto.Notes ?? "",
                    StaffName = StaffName,
                    RemainingBalance = price - dto.InitialPayment
                });
            }

            // SaveChanges واحدة: الاشتراك والدفعة يتحفظوا مع بعض أو يفشلوا مع بعض
            _context.Subscriptions.Add(subscription);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                subscription.Id,
                subscription.Price,
                Paid = dto.InitialPayment,
                Remaining = price - dto.InitialPayment
            });
        }

        public class RenewSubscriptionDto
        {
            public decimal InitialPayment { get; set; }
            public string? PaymentMethod { get; set; }
            public decimal? DiscountedPrice { get; set; }
            public string? Notes { get; set; }
        }

        // التجديد بيعمل اشتراك جديد بنفس الباقة وبسعرها الحالي (بدل ما يعدّل تواريخ القديم)
        // عشان: الاشتراك الجديد يتحاسب عليه، وتاريخ الاشتراكات والتقارير يفضلوا صح
        [HttpPost("{id}/renew")]
        public async Task<IActionResult> RenewSubscribe(int id,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RenewSubscriptionDto? dto = null)
        {
            dto ??= new RenewSubscriptionDto();

            int? shiftId = null;
            if (dto.InitialPayment > 0)
            {
                var (openShiftId, shiftError) = await ShiftQueries.ResolveForMoneyAsync(_context, User);
                if (shiftError != null) return shiftError;
                shiftId = openShiftId;
            }

            var sub = await _context.Subscriptions
                .Include(s => s.Plan)
                .FirstOrDefaultAsync(s => s.Id == id);
            if (sub == null)
                return NotFound(new { message = "الاشتراك غير موجود" });

            var plan = sub.Plan;
            if (!plan.IsActive)
                return BadRequest(new { message = "الباقة دي متوقفة، سجّل اشتراك جديد بباقة تانية" });

            var price = dto.DiscountedPrice ?? plan.Price;
            if (price < 0 || price > plan.Price)
                return BadRequest(new { message = "السعر غير صحيح" });

            if (dto.InitialPayment < 0 || dto.InitialPayment > price)
                return BadRequest(new { message = $"المبلغ المدفوع لازم يكون بين ٠ و {price}" });

            if (dto.InitialPayment > 0 && !AllowedMethods.Contains(dto.PaymentMethod ?? ""))
                return BadRequest(new { message = "طريقة الدفع غير صحيحة" });

            // يبدأ بعد آخر اشتراك للمتدرب لو لسه ساري، أو من النهارده لو خلص
            var today = GymQueries.Today;
            var lastEnd = await _context.Subscriptions
                .Where(s => s.TraineeId == sub.TraineeId)
                .MaxAsync(s => s.EndDate);
            var start = lastEnd >= today ? lastEnd.AddDays(1) : today;

            var renewed = new Subscription
            {
                TraineeId = sub.TraineeId,
                PlanId = plan.Id,
                StartDate = start,
                EndDate = CalcEndDate(start, plan),
                TotalSessions = plan.TotalSessions,
                RemainingSessions = plan.TotalSessions,
                Price = price
            };

            if (dto.InitialPayment > 0)
            {
                renewed.Payments.Add(new Payment
                {
                    CashShiftId = shiftId,
                    Date = AppClock.Now,
                    TraineeId = sub.TraineeId,
                    Amount = dto.InitialPayment,
                    PaymentMethod = dto.PaymentMethod!,
                    Notes = dto.Notes ?? "تجديد",
                    StaffName = StaffName,
                    RemainingBalance = price - dto.InitialPayment
                });
            }

            _context.Subscriptions.Add(renewed);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "تجديد اشتراك",
                $"متدرب #{sub.TraineeId} - {plan.Name} - {price}");

            return Ok(new
            {
                message = "تم التجديد بنجاح",
                subscriptionId = renewed.Id,
                durationInMonths = plan.DurationInMonths,
                startDate = renewed.StartDate,
                endDate = renewed.EndDate,
                price,
                paid = dto.InitialPayment,
                remaining = price - dto.InitialPayment
            });
        }
    }
}
