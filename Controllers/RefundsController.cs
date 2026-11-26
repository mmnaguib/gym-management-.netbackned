using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    /// <summary>
    /// المرتجعات: ترجيع فلوس على دفعة اشتراك أو على بيعة منتجات.
    ///  - الموظف يقدر يرجّع عمليات اتسجلت في ورديته المفتوحة بس (تصحيح غلطة فورية).
    ///  - أي مرتجع تاني (عملية قديمة أو وردية حد تاني) محتاج مدير (صلاحية الموظفين والصلاحيات).
    ///  - المرتجع بيتخصم من الإيراد في تاريخه، وبيتحسب على وردية اللي سجّله، وبيتسجل في سجل العمليات.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Payments)]
    public class RefundsController : ControllerBase
    {
        private readonly AppDbContext _context;
        public RefundsController(AppDbContext context) => _context = context;

        private string Name => ShiftQueries.StaffName(User);
        private bool IsManager =>
            User.GetModulePermission(PermissionModules.StaffPermissions) == ModulePermissions.Allowed;

        // الموظف العادي: يرجّع بس عمليات ورديته المفتوحة
        private async Task<(bool ok, int? myShiftId)> CanRefundAsync(int? transactionShiftId)
        {
            var myShift = await ShiftQueries.OpenShiftIdAsync(_context, User);
            if (IsManager) return (true, myShift);
            return (myShift != null && transactionShiftId == myShift, myShift);
        }

        private const string NeedsManager =
            "المرتجع ده محتاج مدير — الموظف يقدر يرجّع عمليات ورديته المفتوحة بس";

        // ===================== دفعة اشتراك =====================

        // GET api/Refunds/payment/{id} — بيانات الدفعة والمتاح للترجيع
        [HttpGet("payment/{id:int}")]
        public async Task<IActionResult> GetPaymentInfo(int id)
        {
            var p = await _context.Payments.AsNoTracking()
                .Where(x => x.Id == id)
                .Select(x => new
                {
                    x.Id,
                    x.Date,
                    x.Amount,
                    x.RefundedAmount,
                    Refundable = x.Amount - x.RefundedAmount,
                    x.PaymentMethod,
                    x.CashShiftId,
                    x.SubscriptionId,
                    TraineeName = x.Trainee.FirstName + " " + x.Trainee.LastName,
                    PlanName = x.Subscription.Plan.Name,
                    x.Subscription.StartDate,
                    x.Subscription.EndDate,
                    SubscriptionPrice = x.Subscription.Price,
                    SubscriptionNetPaid = x.Subscription.Payments.Sum(y => y.Amount - y.RefundedAmount),
                })
                .FirstOrDefaultAsync();
            if (p == null) return NotFound(new { message = "الدفعة غير موجودة" });

            var (ok, _) = await CanRefundAsync(p.CashShiftId);
            return Ok(new { payment = p, canRefund = ok, reason = ok ? null : NeedsManager });
        }

        public class PaymentRefundDto
        {
            public decimal Amount { get; set; }
            public string Reason { get; set; } = "";
            public string? PaymentMethod { get; set; }
            // إلغاء الاشتراك: ينتهي النهاردة وسعره يبقى = اللي اتدفع فعلًا بعد المرتجع (فمفيش متأخرات)
            public bool CancelSubscription { get; set; }
        }

        // POST api/Refunds/payment/{id}
        [HttpPost("payment/{id:int}")]
        public async Task<IActionResult> RefundPayment(int id, [FromBody] PaymentRefundDto dto)
        {
            var payment = await _context.Payments.Include(p => p.Subscription).FirstOrDefaultAsync(p => p.Id == id);
            if (payment == null) return NotFound(new { message = "الدفعة غير موجودة" });

            var (ok, myShift) = await CanRefundAsync(payment.CashShiftId);
            if (!ok) return StatusCode(403, new { message = NeedsManager });
            var (_, shiftError) = await ShiftQueries.ResolveForMoneyAsync(_context, User);
            if (shiftError != null) return shiftError;

            if (string.IsNullOrWhiteSpace(dto.Reason)) return BadRequest(new { message = "اكتب سبب المرتجع" });
            if (dto.Amount <= 0) return BadRequest(new { message = "المبلغ لازم يكون أكبر من صفر" });

            var refundable = payment.Amount - payment.RefundedAmount;
            if (refundable <= 0) return BadRequest(new { message = "الدفعة دي اترجعت بالكامل قبل كده" });
            if (dto.Amount > refundable) return BadRequest(new { message = $"أقصى مبلغ ممكن يترجع {refundable} ج.م" });

            var method = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? (payment.PaymentMethod ?? "Cash") : dto.PaymentMethod;
            if (!RevenueQueries.AllowedMethods.Contains(method))
                return BadRequest(new { message = "طريقة الدفع غير صحيحة" });

            payment.RefundedAmount += dto.Amount;

            var refund = new Refund
            {
                Type = RefundTypes.Payment,
                PaymentId = payment.Id,
                Amount = dto.Amount,
                PaymentMethod = method,
                Reason = dto.Reason.Trim(),
                CancelledSubscription = dto.CancelSubscription,
                Date = AppClock.Now,
                StaffName = Name,
                CashShiftId = myShift,
            };
            _context.Refunds.Add(refund);

            string? subChange = null;
            if (dto.CancelSubscription)
            {
                var sub = payment.Subscription;
                // الصافي المدفوع بعد المرتجع ده (الدفعة الحالية متعدلة في الذاكرة)
                var otherNet = await _context.Payments
                    .Where(p => p.SubscriptionId == sub.Id && p.Id != payment.Id)
                    .SumAsync(p => (decimal?)(p.Amount - p.RefundedAmount)) ?? 0;
                var netPaid = otherNet + (payment.Amount - payment.RefundedAmount);

                var today = GymQueries.Today;
                subChange = $"سعر {sub.Price}→{netPaid}، نهاية {sub.EndDate}→{(sub.EndDate > today ? today : sub.EndDate)}";
                sub.Price = netPaid;
                if (sub.EndDate > today) sub.EndDate = today;
                if (sub.RemainingSessions != null) sub.RemainingSessions = 0;
            }

            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, Name, dto.CancelSubscription ? "مرتجع + إلغاء اشتراك" : "مرتجع دفعة",
                $"دفعة #{payment.Id} — {dto.Amount} ج.م — {refund.Reason}{(subChange != null ? $" — {subChange}" : "")}");

            return Ok(new { message = "تم تسجيل المرتجع", refund.Id });
        }

        // ===================== بيعة منتجات =====================

        // GET api/Refunds/sale/{id} — المنتجات والكميات المتاحة للترجيع
        [HttpGet("sale/{id:int}")]
        public async Task<IActionResult> GetSaleInfo(int id)
        {
            var sale = await _context.ProductSales.AsNoTracking()
                .Where(s => s.Id == id)
                .Select(s => new
                {
                    s.Id,
                    s.Date,
                    s.TotalAmount,
                    s.PaymentMethod,
                    s.CashShiftId,
                    s.StaffName,
                    Items = s.Items.Select(i => new
                    {
                        i.Id,
                        i.ProductId,
                        ProductName = i.Product.Name,
                        i.Quantity,
                        i.RefundedQuantity,
                        Refundable = i.Quantity - i.RefundedQuantity,
                        UnitPrice = i.UnitPriceAtSale,
                    })
                })
                .FirstOrDefaultAsync();
            if (sale == null) return NotFound(new { message = "البيعة غير موجودة" });

            var (ok, _) = await CanRefundAsync(sale.CashShiftId);
            return Ok(new { sale, canRefund = ok, reason = ok ? null : NeedsManager });
        }

        public class SaleRefundItemDto
        {
            public int SaleItemId { get; set; }
            public int Quantity { get; set; }
        }

        public class SaleRefundDto
        {
            public List<SaleRefundItemDto> Items { get; set; } = new();
            public string Reason { get; set; } = "";
            public string? PaymentMethod { get; set; }
            // المنتج يرجع للمخزون؟ (لا لو تالف/مفتوح)
            public bool Restock { get; set; } = true;
        }

        // POST api/Refunds/sale/{id}
        [HttpPost("sale/{id:int}")]
        public async Task<IActionResult> RefundSale(int id, [FromBody] SaleRefundDto dto)
        {
            var sale = await _context.ProductSales
                .Include(s => s.Items).ThenInclude(i => i.Product)
                .FirstOrDefaultAsync(s => s.Id == id);
            if (sale == null) return NotFound(new { message = "البيعة غير موجودة" });

            var (ok, myShift) = await CanRefundAsync(sale.CashShiftId);
            if (!ok) return StatusCode(403, new { message = NeedsManager });
            var (_, shiftError) = await ShiftQueries.ResolveForMoneyAsync(_context, User);
            if (shiftError != null) return shiftError;

            if (string.IsNullOrWhiteSpace(dto.Reason)) return BadRequest(new { message = "اكتب سبب المرتجع" });

            var lines = (dto.Items ?? new())
                .Where(i => i.Quantity > 0)
                .GroupBy(i => i.SaleItemId)
                .Select(g => new { SaleItemId = g.Key, Quantity = g.Sum(x => x.Quantity) })
                .ToList();
            if (lines.Count == 0) return BadRequest(new { message = "اختار منتج واحد على الأقل للترجيع" });

            var method = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? sale.PaymentMethod : dto.PaymentMethod;
            if (!RevenueQueries.AllowedMethods.Contains(method))
                return BadRequest(new { message = "طريقة الدفع غير صحيحة" });

            var refund = new Refund
            {
                Type = RefundTypes.ProductSale,
                ProductSaleId = sale.Id,
                PaymentMethod = method,
                Reason = dto.Reason.Trim(),
                Date = AppClock.Now,
                StaffName = Name,
                CashShiftId = myShift,
            };

            foreach (var line in lines)
            {
                var item = sale.Items.FirstOrDefault(i => i.Id == line.SaleItemId);
                if (item == null) return BadRequest(new { message = "منتج مش موجود في البيعة دي" });

                var refundable = item.Quantity - item.RefundedQuantity;
                if (line.Quantity > refundable)
                    return BadRequest(new { message = $"أقصى كمية ممكن ترجع من {item.Product.Name} هي {refundable}" });

                item.RefundedQuantity += line.Quantity;
                if (dto.Restock) item.Product.AvaliableQuantity += line.Quantity;

                refund.Items.Add(new RefundItem
                {
                    ProductSaleItemId = item.Id,
                    ProductId = item.ProductId,
                    Quantity = line.Quantity,
                    UnitPrice = item.UnitPriceAtSale,
                    UnitCost = item.UnitCostAtSale > 0 ? item.UnitCostAtSale : item.Product.PurchasePrice,
                    Restocked = dto.Restock,
                });
                refund.Amount += item.UnitPriceAtSale * line.Quantity;
            }

            _context.Refunds.Add(refund);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, Name, "مرتجع منتجات",
                $"بيعة #{sale.Id} — {refund.Amount} ج.م — {string.Join("، ", refund.Items.Select(i => $"{sale.Items.First(x => x.Id == i.ProductSaleItemId).Product.Name} ×{i.Quantity}"))} — {refund.Reason}{(dto.Restock ? "" : " (مرجعش للمخزون)")}");

            return Ok(new { message = "تم تسجيل المرتجع", refund.Id, refund.Amount });
        }

        // ===================== السجل =====================

        // GET api/Refunds?from=2026-11-01&to=2026-11-30
        [HttpGet]
        public async Task<IActionResult> GetList([FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        {
            var today = GymQueries.Today;
            var f = (from ?? new DateOnly(today.Year, today.Month, 1)).ToDateTime(TimeOnly.MinValue);
            var t = (to ?? today).ToDateTime(TimeOnly.MinValue).AddDays(1);

            var list = await _context.Refunds.AsNoTracking()
                .Where(r => r.Date >= f && r.Date < t)
                .OrderByDescending(r => r.Date)
                .Select(r => new
                {
                    r.Id,
                    r.Type,
                    r.Date,
                    r.Amount,
                    r.PaymentMethod,
                    r.Reason,
                    r.CancelledSubscription,
                    r.StaffName,
                    r.CashShiftId,
                    r.PaymentId,
                    r.ProductSaleId,
                    TraineeName = r.Payment != null ? r.Payment.Trainee.FirstName + " " + r.Payment.Trainee.LastName : null,
                })
                .ToListAsync();

            return Ok(new { total = list.Sum(r => r.Amount), count = list.Count, items = list });
        }
    }
}
