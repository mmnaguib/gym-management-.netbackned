using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
public class RejectRequestDto
{
    public string? Reason { get; set; }
}
namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Payments)]
    public class PaymentsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        private string CurrentStaffName =>
            User.StaffName();
        public PaymentsController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        [RequireModule(PermissionModules.Payments, PermissionModules.Dashboard)]
        public async Task<IActionResult> GetPayments() =>
    Ok(await _context.Payments
        .OrderByDescending(p => p.Date)
        .Select(p => new
        {
            p.Id,
            p.Date,
            p.TraineeId,
            p.SubscriptionId,
            PlanId = p.Subscription.PlanId,
            PlanName = p.Subscription.Plan.Name,
            p.Amount,
            p.PaymentMethod,
            p.StaffName,
            p.Notes,
            p.RemainingBalance,
            SubscriptionStartDate = p.Subscription.StartDate
        })
        .ToListAsync());

        // GET api/Payments/ledger?from=2026-11-01&to=2026-11-30&source=Renewal
        // سجل موحّد لكل الإيرادات (دفعات اشتراكات جديدة + تجديدات + بيع منتجات) مع إجمالي كل مصدر
        [HttpGet("ledger")]
        public async Task<IActionResult> GetLedger(
            [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? source = null)
        {
            var today = GymQueries.Today;
            var f = from ?? new DateOnly(today.Year, today.Month, 1);
            var t = to ?? today;
            if (t < f) return BadRequest(new { message = "تاريخ النهاية قبل البداية" });
            if (source != null && !RevenueSources.IsValid(source))
                return BadRequest(new { message = "مصدر إيراد غير معروف" });

            var start = f.ToDateTime(TimeOnly.MinValue);
            var end = t.ToDateTime(TimeOnly.MinValue).AddDays(1);

            // الإجماليات دايمًا لكل المصادر (عشان الكروت)، والجدول حسب الفلتر
            var all = await RevenueQueries.GetEntriesAsync(_context, start, end);
            var items = source == null ? all : all.Where(e => e.Source == source).ToList();

            return Ok(new
            {
                From = f,
                To = t,
                Total = all.Sum(e => e.Amount),
                BySource = RevenueQueries.TotalsBySource(all),
                Items = items.Select(e => new
                {
                    Key = e.IsRefund ? $"Refund-{e.RefId}" : $"{e.Source}-{e.RefId}",
                    e.IsRefund,
                    e.OriginalRefId,
                    e.RefundedAmount,
                    e.CashShiftId,
                    e.Source,
                    e.RefId,
                    e.Date,
                    e.Amount,
                    e.PaymentMethod,
                    MethodLabel = RevenueQueries.MethodLabel(e.PaymentMethod),
                    e.StaffName,
                    e.TraineeId,
                    e.TraineeName,
                    e.Description,
                    e.Notes,
                    e.SubscriptionId
                })
            });
        }

        // GET api/Payments/summary — إيراد النهاردة والشهر مقسم حسب المصدر (لكروت صفحة المدفوعات)
        [HttpGet("summary")]
        [RequireModule(PermissionModules.Payments, PermissionModules.Dashboard)]
        public async Task<IActionResult> GetSummary()
        {
            var today = GymQueries.Today;
            var dayStart = today.ToDateTime(TimeOnly.MinValue);
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var tomorrow = dayStart.AddDays(1);

            var month = await RevenueQueries.GetEntriesAsync(_context, monthStart, tomorrow);
            var todayEntries = month.Where(e => e.Date >= dayStart).ToList();

            return Ok(new
            {
                TodayTotal = todayEntries.Sum(e => e.Amount),
                TodayBySource = RevenueQueries.TotalsBySource(todayEntries),
                MonthTotal = month.Sum(e => e.Amount),
                MonthCount = month.Count(e => !e.IsRefund),
                MonthBySource = RevenueQueries.TotalsBySource(month)
            });
        }

        private static readonly string[] AllowedMethods = { "Cash", "Visa", "VodafoneCash", "Transfer" };
        [HttpPost]
        public async Task<IActionResult> createPayment(PaymentDto dto)
        {
            if (!AllowedMethods.Contains(dto.PaymentMethod))
                return BadRequest("طريقة الدفع غير صحيحة");
            if (dto.Amount <= 0)
                return BadRequest("المبلغ لازم يكون أكبر من صفر");

            var (shiftId, shiftError) = await ShiftQueries.ResolveForMoneyAsync(_context, User);
            if (shiftError != null) return shiftError;

            var subscription = await _context.Subscriptions.FindAsync(dto.SubscriptionId);
            if (subscription == null)
                return NotFound("Subscription not found");

            // مجموع اللي اتدفع قبل كده على نفس الاشتراك
            var paidBefore = await _context.Payments
                .Where(p => p.SubscriptionId == subscription.Id)
                .SumAsync(p => (decimal?)(p.Amount - p.RefundedAmount)) ?? 0;

            var remainingBefore = subscription.Price - paidBefore;

            if (remainingBefore <= 0)
                return BadRequest("الاشتراك ده مسدد بالكامل");

            if (dto.Amount > remainingBefore)
                return BadRequest($"المبلغ أكبر من المتبقي ({remainingBefore})");

            var payment = new Payment
            {
                Date = AppClock.Now,                      // من السيرفر مش من الـ client
                TraineeId = subscription.TraineeId,          // من الاشتراك
                SubscriptionId = subscription.Id,
                Amount = dto.Amount,
                PaymentMethod = dto.PaymentMethod,
                Notes = dto.Notes?.Trim() ?? "",
                StaffName = CurrentStaffName,               // من التوكن (الاسم الكامل زي باقي الشاشات)
                RemainingBalance = remainingBefore - dto.Amount,
                CashShiftId = shiftId
            };

            await _context.Payments.AddAsync(payment);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, CurrentStaffName, "تسجيل دفعة",
                $"اشتراك #{subscription.Id} — {payment.Amount:0.##} ج.م ({RevenueQueries.MethodLabel(payment.PaymentMethod)}) — متبقي {payment.RemainingBalance:0.##}");

            return Ok(new
            {
                payment.Id,
                payment.Date,
                payment.TraineeId,
                payment.SubscriptionId,
                payment.Amount,
                payment.PaymentMethod,
                payment.Notes,
                payment.StaffName,
                payment.RemainingBalance
            });
        }
        // ===================== إيصال الاستلام =====================

        private async Task<object> GymInfoAsync()
        {
            var keys = new[] { SettingKeys.GymName, SettingKeys.GymAddress, SettingKeys.GymPhone, SettingKeys.GymLogo };
            var st = await _context.Settings.AsNoTracking()
                .Where(x => keys.Contains(x.Key))
                .ToDictionaryAsync(x => x.Key, x => x.Value);
            return new
            {
                Name = st.GetValueOrDefault(SettingKeys.GymName) ?? "",
                Address = st.GetValueOrDefault(SettingKeys.GymAddress) ?? "",
                Phone = st.GetValueOrDefault(SettingKeys.GymPhone) ?? "",
                Logo = st.GetValueOrDefault(SettingKeys.GymLogo) ?? ""
            };
        }

        // GET api/Payments/5/receipt — بيانات إيصال استلام دفعة اشتراك (للطباعة)
        [HttpGet("{id:int}/receipt")]
        [RequireModule(PermissionModules.Payments, PermissionModules.Trainees, PermissionModules.NewTrainee, PermissionModules.Plans)]
        public async Task<IActionResult> GetReceipt(int id)
        {
            var p = await _context.Payments.AsNoTracking()
                .Where(x => x.Id == id)
                .Select(x => new
                {
                    x.Id,
                    x.Date,
                    x.Amount,
                    x.RefundedAmount,
                    x.PaymentMethod,
                    x.StaffName,
                    x.Notes,
                    x.SubscriptionId,
                    TraineeId = x.TraineeId,
                    TraineeName = x.Trainee.FirstName + " " + x.Trainee.LastName,
                    x.Trainee.Phone,
                    x.Trainee.CardNumber,
                    PlanName = x.Subscription.Plan.Name,
                    PlanPrice = x.Subscription.Plan.Price,
                    x.Subscription.StartDate,
                    x.Subscription.EndDate,
                    SubscriptionPrice = x.Subscription.Price,
                    x.Subscription.DiscountAmount,
                    OfferName = x.Subscription.Offer != null ? x.Subscription.Offer.Name : null
                })
                .FirstOrDefaultAsync();
            if (p == null) return NotFound(new { message = "الدفعة غير موجودة" });

            // المدفوع لحد الدفعة دي (شامل) والمتبقي بعدها
            var paidUpTo = await _context.Payments
                .Where(x => x.SubscriptionId == p.SubscriptionId && x.Id <= p.Id)
                .SumAsync(x => (decimal?)(x.Amount - x.RefundedAmount)) ?? 0;
            var paidTotal = await _context.Payments
                .Where(x => x.SubscriptionId == p.SubscriptionId)
                .SumAsync(x => (decimal?)(x.Amount - x.RefundedAmount)) ?? 0;

            return Ok(new
            {
                Kind = "Payment",
                ReceiptNo = $"P-{p.Id:D6}",
                p.Id,
                p.Date,
                p.Amount,
                p.RefundedAmount,
                p.PaymentMethod,
                MethodLabel = RevenueQueries.MethodLabel(p.PaymentMethod),
                p.StaffName,
                p.Notes,
                Trainee = new { Id = p.TraineeId, Name = p.TraineeName, p.Phone, p.CardNumber },
                Subscription = new
                {
                    Id = p.SubscriptionId,
                    p.PlanName,
                    p.PlanPrice,
                    p.StartDate,
                    p.EndDate,
                    Price = p.SubscriptionPrice,
                    Discount = p.DiscountAmount,
                    p.OfferName
                },
                PaidUpToThis = paidUpTo,
                RemainingAfter = Math.Max(0, p.SubscriptionPrice - paidUpTo),
                RemainingNow = Math.Max(0, p.SubscriptionPrice - paidTotal),
                Gym = await GymInfoAsync()
            });
        }

        // GET api/Payments/sale/5/receipt — إيصال بيع منتجات
        [HttpGet("sale/{id:int}/receipt")]
        [RequireModule(PermissionModules.Products, PermissionModules.Payments)]
        public async Task<IActionResult> GetSaleReceipt(int id)
        {
            var sale = await _context.ProductSales.AsNoTracking()
                .Where(s => s.Id == id)
                .Select(s => new
                {
                    s.Id,
                    s.Date,
                    s.TotalAmount,
                    s.PaymentMethod,
                    s.StaffName,
                    s.Notes,
                    Items = s.Items.Select(i => new
                    {
                        i.Product.Name,
                        i.Quantity,
                        i.RefundedQuantity,
                        UnitPrice = i.UnitPriceAtSale,
                        Total = i.UnitPriceAtSale * i.Quantity
                    }).ToList()
                })
                .FirstOrDefaultAsync();
            if (sale == null) return NotFound(new { message = "العملية غير موجودة" });

            return Ok(new
            {
                Kind = "Sale",
                ReceiptNo = $"S-{sale.Id:D6}",
                sale.Id,
                sale.Date,
                Amount = sale.TotalAmount,
                sale.PaymentMethod,
                MethodLabel = RevenueQueries.MethodLabel(sale.PaymentMethod),
                sale.StaffName,
                sale.Notes,
                sale.Items,
                Gym = await GymInfoAsync()
            });
        }

        // المتأخرات بتظهر في المدفوعات وفي تبويب المتأخرات في التقارير
        [HttpGet("arrears")]
        [RequireModule(PermissionModules.Payments, PermissionModules.Reports)]
        public async Task<IActionResult> GetArrears()
        {
            var arrears = await _context.Subscriptions
                .Where(s => s.Price > (s.Payments.Sum(p => (decimal?)(p.Amount - p.RefundedAmount)) ?? 0))
                .OrderBy(s => s.StartDate)                     // الأقدم أولًا
                .Select(s => new
                {
                    SubscriptionId = s.Id,
                    s.TraineeId,
                    TraineeName = s.Trainee.FirstName + " " + s.Trainee.LastName,
                    // القاصر: التذكير يروح لولي الأمر
                    Phone = s.Trainee.Parent != null ? s.Trainee.Parent.Phone : s.Trainee.Phone,
                    PlanName = s.Plan.Name,
                    s.StartDate,                               // DateOnly → "2026-11-01"
                    Remaining = s.Price - (s.Payments.Sum(p => (decimal?)(p.Amount - p.RefundedAmount)) ?? 0)
                })
                .ToListAsync();

            return Ok(arrears);
        }

        [HttpGet("requests/pending")]
        public async Task<IActionResult> GetPendingRequests() =>
            Ok(await _context.PaymentRequests
                .Where(r => r.Status == PaymentRequestStatus.Pending)
                .OrderBy(r => r.CreatedAt)
                .Select(r => new
                {
                    r.Id,
                    TraineeName = r.Trainee.FirstName + " " + r.Trainee.LastName,
                    PlanName = r.Subscription.Plan.Name,
                    r.Amount,
                    r.PaymentMethod,
                    r.Notes,
                    r.CreatedAt
                })
                .ToListAsync());

        [HttpPost("requests/{id}/approve")]
        public async Task<IActionResult> ApprovePaymentRequest(int id)
        {
            var request = await _context.PaymentRequests.FindAsync(id);
            if (request == null) return NotFound(new { message = "الطلب غير موجود" });
            if (request.Status != PaymentRequestStatus.Pending)
                return BadRequest(new { message = "الطلب ده اتعالج قبل كده" });

            var (shiftId, shiftError) = await ShiftQueries.ResolveForMoneyAsync(_context, User);
            if (shiftError != null) return shiftError;

            var subscription = await _context.Subscriptions.FindAsync(request.SubscriptionId);
            if (subscription == null) return NotFound(new { message = "الاشتراك غير موجود" });

            // نعيد حساب المتبقي وقت التأكيد، لاحتمال حصول دفعة تانية في نفس الفترة
            var paidBefore = await _context.Payments
                .Where(p => p.SubscriptionId == subscription.Id)
                .SumAsync(p => (decimal?)(p.Amount - p.RefundedAmount)) ?? 0;
            var remainingBefore = subscription.Price - paidBefore;

            if (remainingBefore <= 0)
            {
                request.Status = PaymentRequestStatus.Rejected;
                await _context.SaveChangesAsync();
                return BadRequest(new { message = "الاشتراك اتسدد بالفعل من طريقة تانية" });
            }

            var amount = Math.Min(request.Amount, remainingBefore);

            var payment = new Payment
            {
                Date = AppClock.Now,
                TraineeId = subscription.TraineeId,
                SubscriptionId = subscription.Id,
                Amount = amount,
                PaymentMethod = request.PaymentMethod,
                Notes = $"طلب سداد من ولي الأمر{(request.Notes != null ? $" — {request.Notes}" : "")}",
                StaffName = CurrentStaffName,
                RemainingBalance = remainingBefore - amount,
                CashShiftId = shiftId
            };
            _context.Payments.Add(payment);

            request.Status = PaymentRequestStatus.Approved;
            await _context.SaveChangesAsync();

            await AuditLogger.Log(_context, CurrentStaffName, "تأكيد طلب سداد",
                $"{payment.TraineeId} — {amount} ج.م");

            return Ok(new { message = "تم تأكيد الدفعة", payment.Id });
        }

        [HttpPost("requests/{id}/reject")]
        public async Task<IActionResult> RejectPaymentRequest(int id, RejectRequestDto dto)
        {
            var request = await _context.PaymentRequests.FindAsync(id);
            if (request == null) return NotFound(new { message = "الطلب غير موجود" });
            if (request.Status != PaymentRequestStatus.Pending)
                return BadRequest(new { message = "الطلب ده اتعالج قبل كده" });

            request.Status = PaymentRequestStatus.Rejected;
            await _context.SaveChangesAsync();

            await AuditLogger.Log(_context, CurrentStaffName, "رفض طلب سداد", dto.Reason);

            return Ok(new { message = "تم رفض الطلب" });
        }
    }
}
