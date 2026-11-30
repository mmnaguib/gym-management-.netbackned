using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    // كان فيه endpoint (التعديلات) من غير أي حماية — دلوقتي الكنترولر كله للموظفين بصلاحية المرتبات
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Salaries)]
    public class EmployeeSalaryAdjustmentsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        private readonly IConfiguration _config;
        public EmployeeSalaryAdjustmentsController(AppDbContext context, IConfiguration config)
        {
            _context = context;
            _config = config;
        }

        [HttpGet("salaries")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Salaries)]
        public async Task<IActionResult> GetSalaryEmp()
        {
            // حساب الأدمن الافتراضي (Seed) مش موظف فمالوش مرتب
            var staffSalary = await _context.Staffs
                .ExcludeSeedAdmin(_config)
                .Select(e => new
                {
                    e.Id,
                    e.FullName,
                    e.BasicSalary,
                    e.Type
                })
                .ToListAsync();

            return Ok(staffSalary);
        }
        [HttpGet("{id}/adjustments")]
        public async Task<IActionResult> GetBounsAndDiscounts(
            int id,
            [FromQuery] DateOnly month)
        {
            var startDate = new DateOnly(month.Year, month.Month, 1);
            var endDate = startDate.AddMonths(1);

            var adjustments = await _context.EmployeeSalaryAdjustments
                .Where(a => a.EmployeeId == id &&
                            a.Month >= startDate &&
                            a.Month < endDate)
                .ToListAsync();

            return Ok(adjustments);
        }
        [HttpPost]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Salaries)]
        public async Task<IActionResult> AddBounsAndDiscounts(AdjutmentDto dto)
        {
            var empExists = await _context.Staffs
                .AnyAsync(e => e.Id == dto.EmployeeId);

            if (!empExists)
                return NotFound("Employee not found");

            if (dto.Amount <= 0)
                return BadRequest("Amount must be greater than zero");

            var adjustment = new EmployeeSalaryAdjustment
            {
                EmployeeId = dto.EmployeeId,
                Type = dto.Type,
                Amount = dto.Amount,
                Reason = dto.Reason,
                Month = dto.Month
            };

            _context.EmployeeSalaryAdjustments.Add(adjustment);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "تم إضافة التعديل بنجاح",
                adjustId = adjustment.Id
            });
        }
        [HttpGet("{id}/salaries/calculate")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Salaries)]
        public async Task<IActionResult> CalcNetSalary(
    int id,
    [FromQuery] DateOnly month)
        {
            var emp = await _context.Staffs
                .FirstOrDefaultAsync(e => e.Id == id);

            if (emp == null)
                return NotFound("Employee not found");

            var startDate = new DateOnly(month.Year, month.Month, 1);
            var endDate = startDate.AddMonths(1);

            var adjustments = _context.EmployeeSalaryAdjustments
                .Where(a => a.EmployeeId == id &&
                            a.Month >= startDate &&
                            a.Month < endDate);

            var totalBonuses = await adjustments
                .Where(a => a.Type == EmployeeSalaryAdjustmenType.Bouns)
                .SumAsync(a => (decimal?)a.Amount) ?? 0;

            var totalDeductions = await adjustments
                .Where(a => a.Type == EmployeeSalaryAdjustmenType.Discount)
                .SumAsync(a => (decimal?)a.Amount) ?? 0;

            var netSalary = emp.BasicSalary + totalBonuses - totalDeductions;

            return Ok(new
            {
                EmployeeId = id,
                Name = emp.FullName,
                BasicSalary = emp.BasicSalary,
                TotalBonuses = totalBonuses,
                TotalDeductions = totalDeductions,
                NetSalary = netSalary,
                Status = "Pending"
            });
        }
        [HttpPost("salaries/pay")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.Salaries)]
        public async Task<IActionResult> PaySalary(int id, DateTime month)
        {
            var emp = await _context.Staffs.FindAsync(id);

            if (emp == null)
                return NotFound("Employee not found");

            var startDate = new DateOnly(month.Year, month.Month, 1);
            var endDate = startDate.AddMonths(1);

            // التأكد إن الراتب لم يتم صرفه
            var alreadyPaid = await _context.SalaryPayments
                .AnyAsync(s => s.EmployeeId == id &&
                               s.Month == startDate);

            if (alreadyPaid)
                return BadRequest("تم صرف الراتب بالفعل");

            var adjustments = _context.EmployeeSalaryAdjustments
                .Where(a => a.EmployeeId == id &&
                            a.Month >= startDate &&
                            a.Month < endDate);

            var bonuses = await adjustments
                .Where(a => a.Type == EmployeeSalaryAdjustmenType.Bouns)
                .SumAsync(a => (decimal?)a.Amount) ?? 0;

            var discounts = await adjustments
                .Where(a => a.Type == EmployeeSalaryAdjustmenType.Discount)
                .SumAsync(a => (decimal?)a.Amount) ?? 0;

            var netSalary = emp.BasicSalary + bonuses - discounts;

            if (netSalary < 0)
                return BadRequest("Net salary cannot be negative");

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            try
            {
                var payment = new SalaryPayment
                {
                    EmployeeId = id,
                    Month = startDate,
                    BasicSalary = emp.BasicSalary,
                    TotalBonuses = bonuses,
                    TotalDeductions = discounts,
                    NetSalary = netSalary,
                    PaymentDate = AppClock.TodayDate,
                    Status = "Paid"
                };

                _context.SalaryPayments.Add(payment);

                var expense = new Expense
                {
                    Date = AppClock.TodayDate,
                    Category = "مرتبات",
                    Amount = netSalary,
                    Notes = $"راتب شهر {month:MM/yyyy} - {emp.FullName}",
                    StaffName = User.StaffName()
                };

                _context.Expenses.Add(expense);

                await _context.SaveChangesAsync();

                await AuditLogger.Log(
                    _context,
                    User.StaffName(),
                    "صرف راتب",
                    $"{emp.FullName} - {netSalary}"
                );

                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "تم صرف الراتب بنجاح",
                    employee = emp.FullName,
                    basicSalary = emp.BasicSalary,
                    bonuses,
                    discounts,
                    netSalary
                });
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

    }
}
