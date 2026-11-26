using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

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

        // تصنيفات جاهزة تظهر في الفورم، وأي تصنيف تاني اتكتب قبل كده بيتضاف عليها
        public static readonly string[] DefaultCategories =
        {
            "إيجار", "مرتبات", "كهرباء ومياه", "صيانة أجهزة", "أجهزة ومعدات",
            "تسويق وإعلانات", "نظافة ومستلزمات", "إنترنت وتليفون", "أخرى"
        };

        private string StaffName =>
            User.FindFirst("fullName")?.Value is { Length: > 0 } full ? full : User.FindFirst("name")?.Value ?? "";

        public class ExpenseDto
        {
            [Required] public DateOnly Date { get; set; }
            [Required, MaxLength(100)] public string Category { get; set; } = string.Empty;
            [Range(0.01, 100_000_000)] public decimal Amount { get; set; }
            [MaxLength(500)] public string? Notes { get; set; }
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
                .Select(e => new { e.Id, e.Date, e.Category, e.Amount, e.Notes, e.StaffName })
                .ToListAsync();
            return Ok(rows);
        }

        [HttpGet("categories")]
        public async Task<IActionResult> GetCategories()
        {
            var used = await _context.Expenses.Select(e => e.Category).Distinct().ToListAsync();
            return Ok(DefaultCategories.Concat(used).Distinct().ToList());
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] ExpenseDto dto)
        {
            var expense = new Expense
            {
                Date = dto.Date,
                Category = dto.Category.Trim(),
                Amount = dto.Amount,
                Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
                StaffName = StaffName
            };
            _context.Expenses.Add(expense);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "إضافة مصروف", $"{expense.Category} - {expense.Amount}");
            return Ok(new { expense.Id, message = "تم تسجيل المصروف" });
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> Update(int id, [FromBody] ExpenseDto dto)
        {
            var expense = await _context.Expenses.FindAsync(id);
            if (expense == null) return NotFound(new { message = "المصروف غير موجود" });

            expense.Date = dto.Date;
            expense.Category = dto.Category.Trim();
            expense.Amount = dto.Amount;
            expense.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "تعديل مصروف", $"#{id} {expense.Category} - {expense.Amount}");
            return Ok(new { message = "تم تعديل المصروف" });
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var expense = await _context.Expenses.FindAsync(id);
            if (expense == null) return NotFound(new { message = "المصروف غير موجود" });

            _context.Expenses.Remove(expense);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, StaffName, "حذف مصروف", $"#{id} {expense.Category} - {expense.Amount}");
            return Ok(new { message = "تم حذف المصروف" });
        }
    }
}
