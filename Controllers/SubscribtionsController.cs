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
        private static DateOnly CalcEndDate(DateOnly start, Plan plan) => plan.EndDateFrom(start);

        private string StaffName =>
            User.StaffName();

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

            if (!plan.IsActive)
                return BadRequest(new { message = "الباقة دي متوقفة" });

            // السعر: سعر يدوي بخصم (مايزيدش عن سعر الباقة) أو سعر الباقة بعد العرض الشغال
            if (dto.DiscountedPrice is decimal manual && (manual < 0 || manual > plan.Price))
                return BadRequest(new { message = "السعر غير صحيح" });
            var (price, discount, offerId) = await OfferQueries.ResolvePriceAsync(_context, plan, dto.DiscountedPrice);

            if (dto.InitialPayment > price)
                return BadRequest(new { message = $"المبلغ المدفوع أكبر من سعر الاشتراك ({price:0.##})" });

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
                Price = price,
                DiscountAmount = discount,
                OfferId = offerId
            };

            Payment? firstPayment = null;
            if (dto.InitialPayment > 0)
            {
                subscription.Payments.Add(firstPayment = new Payment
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
            await AuditLogger.Log(_context, StaffName, "اشتراك جديد",
                $"{trainee.FirstName} {trainee.LastName} — {plan.Name} — {price:0.##} ج.م" +
                (discount > 0 ? $" (خصم {discount:0.##})" : "") +
                (dto.InitialPayment > 0 ? $" — مدفوع {dto.InitialPayment:0.##}" : ""));

            return Ok(new
            {
                subscription.Id,
                subscription.Price,
                Discount = discount,
                OfferId = offerId,
                Paid = dto.InitialPayment,
                Remaining = price - dto.InitialPayment,
                PaymentId = firstPayment?.Id   // لطباعة إيصال الاستلام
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

            if (dto.DiscountedPrice is decimal manual && (manual < 0 || manual > plan.Price))
                return BadRequest(new { message = "السعر غير صحيح" });
            var (price, discount, offerId) = await OfferQueries.ResolvePriceAsync(_context, plan, dto.DiscountedPrice);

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
                Price = price,
                DiscountAmount = discount,
                OfferId = offerId
            };

            Payment? renewPayment = null;
            if (dto.InitialPayment > 0)
            {
                renewed.Payments.Add(renewPayment = new Payment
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
                $"متدرب #{sub.TraineeId} - {plan.Name} - {price:0.##}" + (discount > 0 ? $" (خصم {discount:0.##})" : ""));

            return Ok(new
            {
                message = "تم التجديد بنجاح",
                subscriptionId = renewed.Id,
                durationInMonths = plan.DurationInMonths,
                durationUnit = plan.DurationUnit,
                startDate = renewed.StartDate,
                endDate = renewed.EndDate,
                price,
                paid = dto.InitialPayment,
                remaining = price - dto.InitialPayment,
                discount,
                paymentId = renewPayment?.Id
            });
        }

        // ===================== تغيير الباقة (ترقية / تخفيض) =====================

        public class ChangePlanDto
        {
            public int NewPlanId { get; set; }
            // سعر يدوي للباقة الجديدة (اختياري) — غير كده سعرها بعد العرض الشغال
            public decimal? NewPrice { get; set; }
            // true: المدة تتحسب من بداية الاشتراك الحالي (الافتراضي)، false: تبدأ من النهارده
            public bool KeepStartDate { get; set; } = true;
            public decimal Payment { get; set; }          // فرق الترقية المدفوع دلوقتي (اختياري)
            public string? PaymentMethod { get; set; }
            public string? Notes { get; set; }
        }

        private record ChangePlanPreview(
            Subscription Sub, Plan OldPlan, Plan NewPlan, decimal NewPrice, decimal Discount, int? OfferId,
            DateOnly NewStart, DateOnly NewEnd, int? NewTotal, int? NewRemaining, decimal Paid, string Type);

        private async Task<(ChangePlanPreview? preview, IActionResult? error)> BuildChangeAsync(int id, ChangePlanDto dto)
        {
            var sub = await _context.Subscriptions
                .Include(s => s.Plan)
                .Include(s => s.Freezes)
                .FirstOrDefaultAsync(s => s.Id == id);
            if (sub == null) return (null, NotFound(new { message = "الاشتراك غير موجود" }));

            var today = GymQueries.Today;
            if (sub.EndDate < today)
                return (null, BadRequest(new { message = "الاشتراك ده خلص — جدّد بالباقة الجديدة بدل التغيير" }));
            if (sub.PlanId == dto.NewPlanId)
                return (null, BadRequest(new { message = "ده نفس الباقة الحالية" }));

            var newPlan = await _context.Plans.FirstOrDefaultAsync(p => p.Id == dto.NewPlanId);
            if (newPlan == null || !newPlan.IsActive)
                return (null, BadRequest(new { message = "الباقة الجديدة غير موجودة أو متوقفة" }));

            if (dto.NewPrice is decimal manual && (manual < 0 || manual > newPlan.Price))
                return (null, BadRequest(new { message = "السعر غير صحيح" }));
            var (price, discount, offerId) = await OfferQueries.ResolvePriceAsync(_context, newPlan, dto.NewPrice);

            // أيام التجميد اللي اتضافت على الاشتراك بتفضل محسوبة
            var freezeDays = sub.Freezes.Where(f => f.Days > 0).Sum(f => f.Days);
            var start = dto.KeepStartDate ? sub.StartDate : (sub.StartDate > today ? sub.StartDate : today);
            var end = CalcEndDate(start, newPlan).AddDays(freezeDays);
            if (end < today)
                return (null, BadRequest(new { message = "مدة الباقة الجديدة من بداية الاشتراك خلصت خلاص — اختار \"تبدأ من النهارده\"" }));

            // الحصص: اللي اتستخدم بيتخصم من حصص الباقة الجديدة
            int? newTotal = newPlan.TotalSessions;
            int? newRemaining = newTotal;
            if (newTotal.HasValue)
            {
                var used = sub.TotalSessions.HasValue && sub.RemainingSessions.HasValue
                    ? sub.TotalSessions.Value - sub.RemainingSessions.Value
                    : await _context.Attendance.CountAsync(a => a.SubscriptionId == sub.Id);
                // لو بدأ من جديد النهارده الحصص كاملة
                newRemaining = dto.KeepStartDate ? Math.Max(0, newTotal.Value - used) : newTotal.Value;
            }

            var paid = await _context.Payments
                .Where(p => p.SubscriptionId == sub.Id)
                .SumAsync(p => (decimal?)(p.Amount - p.RefundedAmount)) ?? 0;

            var type = price > sub.Price ? PlanChangeTypes.Upgrade
                : price < sub.Price ? PlanChangeTypes.Downgrade
                : PlanChangeTypes.Change;

            return (new ChangePlanPreview(sub, sub.Plan, newPlan, price, discount, offerId,
                start, end, newTotal, newRemaining, paid, type), null);
        }

        // POST api/Subscribtions/5/change-plan/preview — يحسب الفرق قبل التأكيد
        [HttpPost("{id:int}/change-plan/preview")]
        [SkipAudit]
        public async Task<IActionResult> PreviewChangePlan(int id, [FromBody] ChangePlanDto dto)
        {
            var (p, error) = await BuildChangeAsync(id, dto);
            if (error != null) return error;
            return Ok(ChangeResponse(p!));
        }

        private static object ChangeResponse(ChangePlanPreview p) => new
        {
            p.Type,
            OldPlan = new { p.OldPlan.Id, p.OldPlan.Name, Price = p.Sub.Price, p.Sub.StartDate, p.Sub.EndDate, p.Sub.TotalSessions, p.Sub.RemainingSessions },
            NewPlan = new { p.NewPlan.Id, p.NewPlan.Name, PlanPrice = p.NewPlan.Price, Price = p.NewPrice, StartDate = p.NewStart, EndDate = p.NewEnd, TotalSessions = p.NewTotal, RemainingSessions = p.NewRemaining },
            p.Discount,
            p.Paid,
            // موجب = العميل عليه فلوس، سالب = ليه فلوس (رصيد زيادة ممكن يترجعله من المرتجعات)
            Balance = p.NewPrice - p.Paid,
            PriceDifference = p.NewPrice - p.Sub.Price
        };

        // POST api/Subscribtions/5/change-plan — ترقية أو تخفيض الباقة على نفس الاشتراك
        // الاشتراك بيتعدّل (الباقة/السعر/النهاية/الحصص) والدفعات القديمة بتفضل عليه، والتغيير بيتسجل في السجل
        [HttpPost("{id:int}/change-plan")]
        [RequireModule(PermissionModules.Plans, FullAccess = true)]
        public async Task<IActionResult> ChangePlan(int id, [FromBody] ChangePlanDto dto)
        {
            var (p, error) = await BuildChangeAsync(id, dto);
            if (error != null) return error;
            var c = p!;

            var balance = c.NewPrice - c.Paid;
            if (dto.Payment < 0)
                return BadRequest(new { message = "المبلغ غير صحيح" });
            if (dto.Payment > 0 && dto.Payment > balance)
                return BadRequest(new { message = $"المبلغ أكبر من المتبقي على الباقة الجديدة ({Math.Max(0, balance):0.##})" });
            if (dto.Payment > 0 && !AllowedMethods.Contains(dto.PaymentMethod ?? ""))
                return BadRequest(new { message = "طريقة الدفع غير صحيحة" });

            int? shiftId = null;
            if (dto.Payment > 0)
            {
                var (openShiftId, shiftError) = await ShiftQueries.ResolveForMoneyAsync(_context, User);
                if (shiftError != null) return shiftError;
                shiftId = openShiftId;
            }

            await using var tx = await _context.Database.BeginTransactionAsync();

            var change = new SubscriptionPlanChange
            {
                SubscriptionId = c.Sub.Id,
                Type = c.Type,
                OldPlanId = c.OldPlan.Id,
                NewPlanId = c.NewPlan.Id,
                OldPrice = c.Sub.Price,
                NewPrice = c.NewPrice,
                OldEndDate = c.Sub.EndDate,
                NewEndDate = c.NewEnd,
                OldTotalSessions = c.Sub.TotalSessions,
                NewTotalSessions = c.NewTotal,
                Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
                Date = AppClock.Now,
                StaffName = StaffName
            };
            _context.SubscriptionPlanChanges.Add(change);

            c.Sub.PlanId = c.NewPlan.Id;
            c.Sub.Price = c.NewPrice;
            c.Sub.DiscountAmount = c.Discount;
            c.Sub.OfferId = c.OfferId;
            c.Sub.StartDate = c.NewStart;
            c.Sub.EndDate = c.NewEnd;
            c.Sub.TotalSessions = c.NewTotal;
            c.Sub.RemainingSessions = c.NewRemaining;

            Payment? payment = null;
            if (dto.Payment > 0)
            {
                payment = new Payment
                {
                    Date = AppClock.Now,
                    TraineeId = c.Sub.TraineeId,
                    SubscriptionId = c.Sub.Id,
                    Amount = dto.Payment,
                    PaymentMethod = dto.PaymentMethod,
                    Notes = $"فرق {(c.Type == PlanChangeTypes.Upgrade ? "ترقية" : "تغيير")} باقة: {c.OldPlan.Name} ← {c.NewPlan.Name}",
                    StaffName = StaffName,
                    RemainingBalance = balance - dto.Payment,
                    CashShiftId = shiftId
                };
                _context.Payments.Add(payment);
            }

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            var typeLabel = c.Type == PlanChangeTypes.Upgrade ? "ترقية باقة"
                : c.Type == PlanChangeTypes.Downgrade ? "تخفيض باقة" : "تغيير باقة";
            await AuditLogger.Log(_context, StaffName, typeLabel,
                $"اشتراك #{c.Sub.Id}: {c.OldPlan.Name} ({change.OldPrice:0.##}) ← {c.NewPlan.Name} ({c.NewPrice:0.##})" +
                (dto.Payment > 0 ? $" — مدفوع {dto.Payment:0.##}" : ""));

            var newBalance = balance - dto.Payment;
            return Ok(new
            {
                message = newBalance < 0
                    ? $"تم {typeLabel} — العميل ليه {-newBalance:0.##} ج.م زيادة، تقدر ترجعهاله من المرتجعات"
                    : $"تم {typeLabel} بنجاح",
                type = c.Type,
                subscriptionId = c.Sub.Id,
                price = c.NewPrice,
                endDate = c.NewEnd,
                balance = newBalance,
                paymentId = payment?.Id
            });
        }

        // GET api/Subscribtions/5/plan-changes — سجل تغييرات الباقة للاشتراك
        [HttpGet("{id:int}/plan-changes")]
        [RequireModule(PermissionModules.Plans, PermissionModules.Trainees)]
        public async Task<IActionResult> GetPlanChanges(int id)
        {
            var changes = await _context.SubscriptionPlanChanges.AsNoTracking()
                .Where(c => c.SubscriptionId == id)
                .OrderByDescending(c => c.Date)
                .ToListAsync();
            var planIds = changes.SelectMany(c => new[] { c.OldPlanId, c.NewPlanId }).Distinct().ToList();
            var names = await _context.Plans.AsNoTracking()
                .Where(p => planIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name);

            return Ok(changes.Select(c => new
            {
                c.Id,
                c.Type,
                OldPlan = names.GetValueOrDefault(c.OldPlanId, "—"),
                NewPlan = names.GetValueOrDefault(c.NewPlanId, "—"),
                c.OldPrice,
                c.NewPrice,
                c.OldEndDate,
                c.NewEndDate,
                c.Notes,
                c.Date,
                c.StaffName
            }));
        }
    }
}
