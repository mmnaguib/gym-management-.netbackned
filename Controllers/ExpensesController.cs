using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Expenses)]
    public class ExpensesController : ControllerBase
    {
        private readonly AppDbContext _context;
        public ExpensesController(AppDbContext context) => _context = context;

        // التصنيفات الافتراضية لحد ما المدير يعدّلها من الإعدادات
        public static readonly string[] DefaultCategories =
        {
            "إيجار", "مرتبات", "كهرباء ومياه", "صيانة أجهزة", "أجهزة ومعدات",
            "تسويق وإعلانات", "نظافة ومستلزمات", "إنترنت وتليفون", "أخرى"
        };

        // تصنيفات بيستخدمها السيستم نفسه (صرف المرتبات / صيانة الأجهزة) فمينفعش تتمسح
        public static readonly string[] SystemCategories = { "مرتبات", "أجهزة ومعدات" };

        public const string CategoriesSettingKey = "ExpenseCategories";
        private static readonly string[] AllowedMethods = { "Cash", "Visa", "VodafoneCash", "Transfer" };

        private string StaffName =>
            User.StaffName();

        public class ExpenseDto
        {
            [Required] public DateOnly Date { get; set; }
            [Required, MaxLength(100)] public string Category { get; set; } = string.Empty;
            [Range(0.01, 100_000_000)] public decimal Amount { get; set; }
            [MaxLength(500)] public string? Notes { get; set; }
            // Cash / Visa / VodafoneCash / Transfer — الافتراضي كاش
            public string? PaymentMethod { get; set; }
            // الكاش اتصرف من درج الوردية المفتوحة؟ (الافتراضي أيوه لو كاش)
            public bool? FromDrawer { get; set; }
        }

        public static async Task<List<string>> LoadCategoriesAsync(AppDbContext ctx)
        {
            var raw = await ctx.Settings.AsNoTracking()
                .Where(s => s.Key == CategoriesSettingKey)
                .Select(s => s.Value)
                .FirstOrDefaultAsync();

            List<string>? list = null;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try { list = JsonSerializer.Deserialize<List<string>>(raw); }
                catch (JsonException) { list = null; }
            }
            list ??= DefaultCategories.ToList();
            // تصنيفات السيستم موجودة دايمًا
            foreach (var c in SystemCategories)
                if (!list.Contains(c)) list.Add(c);
            return list;
        }

        [HttpGet]
        public async Task<IActionResult> GetExpenses([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? category)
        {
            var q = _context.Expenses.AsQueryable();
            if (from != null) q = q.Where(e => e.Date >= from);
            if (to != null) q = q.Where(e => e.Date <= to);
            if (!string.IsNullOrWhiteSpace(category)) q = q.Where(e => e.Category == category);

            var rows = await q
                .OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
                .Select(e => new
                {
                    e.Id,
                    e.Date,
                    e.Category,
                    e.Amount,
                    e.Notes,
                    e.StaffName,
                    PaymentMethod = e.PaymentMethod ?? "Cash",
                    e.CashShiftId,
                    // مصروف اتصرف من وردية اتقفلت → مينفعش يتعدّل مبلغه أو يتمسح
                    Locked = e.CashShift != null && e.CashShift.ClosedAt != null
                })
                .ToListAsync();
            return Ok(rows);
        }

        // GET api/Expenses/categories — القايمة المسموح بيها بس (مش أي كلام)
        [HttpGet("categories")]
        public async Task<IActionResult> GetCategories() => Ok(await LoadCategoriesAsync(_context));

        public class CategoriesDto
        {
            public List<string>? Categories { get; set; }
        }

        // PUT api/Expenses/categories — المدير بيحدد التصنيفات
        [HttpPut("categories")]
        [RequireModule(PermissionModules.Settings, FullAccess = true)]
        public async Task<IActionResult> UpdateCategories([FromBody] CategoriesDto dto)
        {
            var list = (dto.Categories ?? new())
                .Select(c => (c ?? "").Trim())
                .Where(c => c.Length > 0)
                .Distinct()
                .ToList();

            if (list.Any(c => c.Length > 100))
                return BadRequest(new { message = "اسم التصنيف طويل (١٠٠ حرف بالكتير)" });
            if (list.Count > 60)
                return BadRequest(new { message = "عدد التصنيفات كبير" });
            foreach (var c in SystemCategories)
                if (!list.Contains(c)) list.Add(c);

            var row = await _context.Settings.FirstOrDefaultAsync(s => s.Key == CategoriesSettingKey);
            var json = JsonSerializer.Serialize(list);
            if (row == null) _context.Settings.Add(new Setting { Key = CategoriesSettingKey, Value = json });
            else row.Value = json;
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "تعديل تصنيفات المصروفات", string.Join("، ", list));

            return Ok(new { message = "تم حفظ التصنيفات", categories = list });
        }

        private async Task<IActionResult?> ValidateAsync(ExpenseDto dto, string? currentCategory = null)
        {
            var category = dto.Category.Trim();
            var categories = await LoadCategoriesAsync(_context);
            // التعديل يقبل التصنيف القديم حتى لو اتشال من القايمة
            if (!categories.Contains(category) && category != currentCategory)
                return BadRequest(new { message = $"التصنيف \"{category}\" مش موجود — اختار من القايمة أو ضيفه من إعدادات التصنيفات" });

            var method = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? "Cash" : dto.PaymentMethod;
            if (!AllowedMethods.Contains(method))
                return BadRequest(new { message = "طريقة الدفع غير صحيحة" });
            return null;
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] ExpenseDto dto)
        {
            var invalid = await ValidateAsync(dto);
            if (invalid != null) return invalid;

            var method = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? "Cash" : dto.PaymentMethod;

            // الكاش من الدرج بيتربط بوردية الموظف المفتوحة وبيتخصم من الكاش المتوقع
            int? shiftId = null;
            if (method == "Cash" && (dto.FromDrawer ?? true))
            {
                var (openShiftId, shiftError) = await ShiftQueries.ResolveForMoneyAsync(_context, User);
                if (shiftError != null) return shiftError;
                shiftId = openShiftId;
            }

            var expense = new Expense
            {
                Date = dto.Date,
                Category = dto.Category.Trim(),
                Amount = dto.Amount,
                Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
                StaffName = StaffName,
                PaymentMethod = method,
                CashShiftId = shiftId
            };
            _context.Expenses.Add(expense);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "إضافة مصروف",
                $"{expense.Category} - {expense.Amount}{(shiftId != null ? $" (من درج وردية #{shiftId})" : "")}");
            return Ok(new
            {
                expense.Id,
                expense.CashShiftId,
                message = shiftId != null ? "تم تسجيل المصروف واتخصم من درج الوردية" : "تم تسجيل المصروف"
            });
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> Update(int id, [FromBody] ExpenseDto dto)
        {
            var expense = await _context.Expenses.Include(e => e.CashShift).FirstOrDefaultAsync(e => e.Id == id);
            if (expense == null) return NotFound(new { message = "المصروف غير موجود" });

            var invalid = await ValidateAsync(dto, expense.Category);
            if (invalid != null) return invalid;

            var method = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? (expense.PaymentMethod ?? "Cash") : dto.PaymentMethod;

            // وردية متقفلة: الدرج اتعدّ خلاص، فالمبلغ والطريقة ثابتين
            if (expense.CashShift is { ClosedAt: not null } && (dto.Amount != expense.Amount || method != (expense.PaymentMethod ?? "Cash")))
                return BadRequest(new { message = "المصروف ده اتصرف من وردية اتقفلت — مينفعش تغيّر المبلغ أو طريقة الدفع" });

            // لو بقى مش كاش يتفك من الدرج
            if (method != "Cash" && expense.CashShift is not { ClosedAt: not null })
                expense.CashShiftId = null;

            expense.Date = dto.Date;
            expense.Category = dto.Category.Trim();
            expense.Amount = dto.Amount;
            expense.PaymentMethod = method;
            expense.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "تعديل مصروف", $"#{id} {expense.Category} - {expense.Amount}");
            return Ok(new { message = "تم تعديل المصروف" });
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var expense = await _context.Expenses.Include(e => e.CashShift).FirstOrDefaultAsync(e => e.Id == id);
            if (expense == null) return NotFound(new { message = "المصروف غير موجود" });
            if (expense.CashShift is { ClosedAt: not null })
                return BadRequest(new { message = "المصروف ده اتصرف من وردية اتقفلت — مينفعش يتمسح" });

            _context.Expenses.Remove(expense);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "حذف مصروف", $"#{id} {expense.Category} - {expense.Amount}");
            return Ok(new { message = "تم حذف المصروف" });
        }
    }
}
