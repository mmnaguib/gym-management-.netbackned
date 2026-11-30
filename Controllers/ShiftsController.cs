using gym.Data;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    /// <summary>
    /// ورديات الخزنة: فتح الوردية برصيد البداية → كل العمليات بتتربط بيها → قفلها بعدّ الكاش الفعلي
    /// والسيستم يحسب الكاش المتوقع والفرق (عجز/زيادة).
    /// الموظف بيشوف وردياته بس، والمدير (صلاحية الموظفين والصلاحيات) بيشوف الكل ويقدر يقفل أي وردية.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.Shifts)]
    public class ShiftsController : ControllerBase
    {
        private record TxRow(string Kind, int Id, DateTime Date, decimal Amount, string? PaymentMethod, string Description);

        private readonly AppDbContext _context;
        public ShiftsController(AppDbContext context) => _context = context;

        private string Uid => ShiftQueries.UserId(User);
        private string Name => ShiftQueries.StaffName(User);
        private bool IsManager =>
            User.GetModulePermission(PermissionModules.StaffPermissions) == ModulePermissions.Allowed;

        private bool CanAccess(CashShift s) => IsManager || s.StaffUserId == Uid;

        private static object ShiftDto(CashShift s) => new
        {
            s.Id,
            s.StaffUserId,
            s.StaffName,
            s.OpenedAt,
            s.OpeningCash,
            s.OpenNotes,
            s.ClosedAt,
            s.ClosedByName,
            s.CountedCash,
            s.ExpectedCash,
            s.Difference,
            s.CloseNotes,
            IsOpen = s.ClosedAt == null,
            AutoClosed = s.ClosedByName == ShiftQueries.AutoClosedBy,
        };

        // ===================== الوردية الحالية =====================

        // GET api/Shifts/current
        [HttpGet("current")]
        public async Task<IActionResult> GetCurrent()
        {
            // لو ورديته عدّت وقت القفل التلقائي تتقفل الأول
            await ShiftQueries.AutoCloseOverdueAsync(_context, Uid);
            var settings = await ShiftSettings.LoadAsync(_context);

            // ورديات ليّا اتقفلت تلقائي ومحدش عدّها
            var pendingCount = await _context.CashShifts.AsNoTracking()
                .Where(s => s.StaffUserId == Uid && s.ClosedAt != null && s.CountedCash == null)
                .OrderByDescending(s => s.ClosedAt)
                .Take(5)
                .Select(s => new { s.Id, s.OpenedAt, s.ClosedAt, s.ExpectedCash })
                .ToListAsync();

            var shift = await _context.CashShifts.AsNoTracking()
                .FirstOrDefaultAsync(s => s.StaffUserId == Uid && s.ClosedAt == null);

            var settingsDto = new
            {
                settings.RequireOpen,
                settings.AutoCloseMode,
                settings.AutoCloseHours,
                AutoCloseTime = settings.AutoCloseTime.ToString("HH:mm"),
            };

            if (shift == null)
            {
                // آخر وردية اتقفلت في الجيم (أي موظف) — رصيد البداية المقترح = اللي سابته
                var last = await _context.CashShifts.AsNoTracking()
                    .Where(s => s.ClosedAt != null)
                    .OrderByDescending(s => s.ClosedAt)
                    .Select(s => new
                    {
                        s.Id,
                        s.StaffName,
                        s.ClosedAt,
                        s.CountedCash,
                        s.ExpectedCash,
                        s.CloseNotes,
                        AutoClosed = s.ClosedByName == ShiftQueries.AutoClosedBy
                    })
                    .FirstOrDefaultAsync();

                // عمليات اتسجلت النهاردة باسمي من غير وردية (نسي يفتح)
                var todayStart = AppClock.Today;
                var unassigned =
                    await _context.Payments.CountAsync(p => p.CashShiftId == null && p.Date >= todayStart && p.StaffName == Name) +
                    await _context.ProductSales.CountAsync(s => s.CashShiftId == null && s.Date >= todayStart && s.StaffName == Name);

                return Ok(new
                {
                    Shift = (object?)null,
                    Summary = (object?)null,
                    SuggestedOpeningCash = last?.CountedCash ?? last?.ExpectedCash ?? 0,
                    LastShift = last,
                    UnassignedToday = unassigned,
                    AutoCloseAt = (DateTime?)null,
                    PendingCount = pendingCount,
                    Settings = settingsDto
                });
            }

            return Ok(new
            {
                Shift = ShiftDto(shift),
                Summary = await ShiftQueries.SummarizeAsync(_context, shift),
                SuggestedOpeningCash = (decimal?)null,
                LastShift = (object?)null,
                UnassignedToday = 0,
                AutoCloseAt = settings.CutoffFor(shift.OpenedAt),
                PendingCount = pendingCount,
                Settings = settingsDto
            });
        }

        public class OpenShiftDto
        {
            public decimal OpeningCash { get; set; }
            public string? Notes { get; set; }
        }

        // POST api/Shifts/open
        [HttpPost("open")]
        public async Task<IActionResult> Open([FromBody] OpenShiftDto dto)
        {
            if (Uid.Length == 0) return Forbid();
            if (dto.OpeningCash < 0) return BadRequest(new { message = "رصيد البداية مينفعش يكون بالسالب" });

            if (await _context.CashShifts.AnyAsync(s => s.StaffUserId == Uid && s.ClosedAt == null))
                return BadRequest(new { message = "عندك وردية مفتوحة بالفعل، اقفلها الأول" });

            var shift = new CashShift
            {
                StaffUserId = Uid,
                StaffName = Name,
                OpenedAt = AppClock.Now,
                OpeningCash = dto.OpeningCash,
                OpenNotes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
            };
            _context.CashShifts.Add(shift);

            // لو آخر وردية اتقفلت تلقائي ومحدش عدّها: الكاش اللي لقيته دلوقتي هو اللي هي سابته فعلًا
            // فبنسجله كعدّ ليها ونطلع فرقها (عجز/زيادة) على صاحبها، مش عليك
            var previous = await _context.CashShifts
                .Where(s => s.ClosedAt != null)
                .OrderByDescending(s => s.ClosedAt)
                .FirstOrDefaultAsync();
            string? prevNote = null;
            if (previous != null && previous.CountedCash == null && previous.ClosedByName == ShiftQueries.AutoClosedBy)
            {
                previous.CountedCash = dto.OpeningCash;
                previous.Difference = dto.OpeningCash - (previous.ExpectedCash ?? 0);
                previous.CloseNotes = $"{previous.CloseNotes} — اتعدّت عند فتح وردية {Name}";
                prevNote = $"وردية #{previous.Id} ({previous.StaffName}) اتعدّت: {dto.OpeningCash} ج.م، الفرق {previous.Difference} ج.م";
            }

            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, Name, "فتح وردية",
                $"وردية #{shift.Id} — رصيد البداية {shift.OpeningCash} ج.م{(prevNote != null ? " — " + prevNote : "")}");

            return Ok(new { message = "تم فتح الوردية", shift = ShiftDto(shift) });
        }

        public class MovementDto
        {
            public string Type { get; set; } = CashMovementTypes.Out;
            public decimal Amount { get; set; }
            public string Reason { get; set; } = "";
        }

        // POST api/Shifts/{id}/movements  — سحب/إيداع يدوي (مصروف نثري، تسليم للإدارة، فكة)
        [HttpPost("{id:int}/movements")]
        public async Task<IActionResult> AddMovement(int id, [FromBody] MovementDto dto)
        {
            var shift = await _context.CashShifts.FindAsync(id);
            if (shift == null) return NotFound(new { message = "الوردية غير موجودة" });
            if (!CanAccess(shift)) return Forbid();
            if (shift.ClosedAt != null) return BadRequest(new { message = "الوردية مقفولة" });

            if (dto.Type != CashMovementTypes.In && dto.Type != CashMovementTypes.Out)
                return BadRequest(new { message = "نوع الحركة غير صحيح" });
            if (dto.Amount <= 0) return BadRequest(new { message = "المبلغ لازم يكون أكبر من صفر" });
            if (string.IsNullOrWhiteSpace(dto.Reason)) return BadRequest(new { message = "اكتب السبب" });

            var m = new CashMovement
            {
                CashShiftId = id,
                Type = dto.Type,
                Amount = dto.Amount,
                Reason = dto.Reason.Trim(),
                Date = AppClock.Now,
                StaffName = Name,
            };
            _context.CashMovements.Add(m);
            await _context.SaveChangesAsync();
            await AuditLogger.Log(_context, Name, dto.Type == CashMovementTypes.In ? "إيداع في الدرج" : "سحب من الدرج",
                $"وردية #{id} — {dto.Amount} ج.م — {m.Reason}");

            return Ok(new { message = "تم تسجيل الحركة", m.Id });
        }

        public class CloseShiftDto
        {
            public decimal CountedCash { get; set; }
            public string? Notes { get; set; }
        }

        // POST api/Shifts/{id}/close
        [HttpPost("{id:int}/close")]
        public async Task<IActionResult> Close(int id, [FromBody] CloseShiftDto dto)
        {
            var shift = await _context.CashShifts.FindAsync(id);
            if (shift == null) return NotFound(new { message = "الوردية غير موجودة" });
            if (!CanAccess(shift)) return Forbid();
            if (shift.ClosedAt != null) return BadRequest(new { message = "الوردية مقفولة بالفعل" });
            if (dto.CountedCash < 0) return BadRequest(new { message = "المبلغ مينفعش يكون بالسالب" });

            var summary = await ShiftQueries.SummarizeAsync(_context, shift);
            var diff = dto.CountedCash - summary.ExpectedCash;

            // لو فيه فرق لازم سبب
            if (diff != 0 && string.IsNullOrWhiteSpace(dto.Notes))
                return BadRequest(new { message = "فيه فرق في الدرج — اكتب ملاحظة بالسبب قبل القفل" });

            shift.ClosedAt = AppClock.Now;
            shift.ClosedByName = Name;
            shift.CountedCash = dto.CountedCash;
            shift.ExpectedCash = summary.ExpectedCash;
            shift.Difference = diff;
            shift.CloseNotes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
            await _context.SaveChangesAsync();

            var diffText = diff == 0 ? "مظبوط" : diff < 0 ? $"عجز {-diff} ج.م" : $"زيادة {diff} ج.م";
            await AuditLogger.Log(_context, Name, "قفل وردية",
                $"وردية #{id} ({shift.StaffName}) — متوقع {summary.ExpectedCash} / فعلي {dto.CountedCash} — {diffText}");

            return Ok(new { message = "تم قفل الوردية", shift = ShiftDto(shift), summary });
        }

        // POST api/Shifts/{id}/count — كتابة العدّ لوردية اتقفلت تلقائي من غير عدّ
        [HttpPost("{id:int}/count")]
        public async Task<IActionResult> CountLater(int id, [FromBody] CloseShiftDto dto)
        {
            var shift = await _context.CashShifts.FindAsync(id);
            if (shift == null) return NotFound(new { message = "الوردية غير موجودة" });
            if (!CanAccess(shift)) return Forbid();
            if (shift.ClosedAt == null) return BadRequest(new { message = "الوردية لسه مفتوحة — اقفلها عادي" });
            if (shift.CountedCash != null) return BadRequest(new { message = "الوردية دي اتعدّت بالفعل" });
            if (dto.CountedCash < 0) return BadRequest(new { message = "المبلغ مينفعش يكون بالسالب" });

            var diff = dto.CountedCash - (shift.ExpectedCash ?? 0);
            if (diff != 0 && string.IsNullOrWhiteSpace(dto.Notes))
                return BadRequest(new { message = "فيه فرق في الدرج — اكتب ملاحظة بالسبب" });

            shift.CountedCash = dto.CountedCash;
            shift.Difference = diff;
            if (!string.IsNullOrWhiteSpace(dto.Notes))
                shift.CloseNotes = $"{shift.CloseNotes} — {dto.Notes.Trim()} ({Name})";
            await _context.SaveChangesAsync();

            await AuditLogger.Log(_context, Name, "عدّ وردية متقفلة تلقائي",
                $"وردية #{id} ({shift.StaffName}) — متوقع {shift.ExpectedCash} / فعلي {dto.CountedCash} — الفرق {diff}");

            return Ok(new { message = "تم تسجيل العدّ", shift = ShiftDto(shift) });
        }

        // ===================== الإعدادات =====================

        public class ShiftSettingsDto
        {
            public bool RequireOpen { get; set; } = true;
            public string AutoCloseMode { get; set; } = ShiftSettings.ModeHours;
            public int AutoCloseHours { get; set; } = 12;
            public string AutoCloseTime { get; set; } = "03:00";
        }

        // GET api/Shifts/settings
        [HttpGet("settings")]
        [RequireModule(PermissionModules.Shifts, PermissionModules.Settings)]
        public async Task<IActionResult> GetSettings()
        {
            var s = await ShiftSettings.LoadAsync(_context);
            return Ok(new ShiftSettingsDto
            {
                RequireOpen = s.RequireOpen,
                AutoCloseMode = s.AutoCloseMode,
                AutoCloseHours = s.AutoCloseHours,
                AutoCloseTime = s.AutoCloseTime.ToString("HH:mm"),
            });
        }

        // PUT api/Shifts/settings — لصاحب صلاحية الإعدادات الكاملة
        [HttpPut("settings")]
        [RequireModule(PermissionModules.Settings)]
        public async Task<IActionResult> UpdateSettings([FromBody] ShiftSettingsDto dto)
        {
            if (User.GetModulePermission(PermissionModules.Settings) != ModulePermissions.Allowed)
                return Forbid();

            if (dto.AutoCloseMode != ShiftSettings.ModeOff &&
                dto.AutoCloseMode != ShiftSettings.ModeHours &&
                dto.AutoCloseMode != ShiftSettings.ModeTime)
                return BadRequest(new { message = "طريقة القفل التلقائي غير صحيحة" });
            if (dto.AutoCloseHours is < 1 or > 48)
                return BadRequest(new { message = "عدد الساعات لازم يكون من 1 لـ 48" });
            if (!TimeOnly.TryParse(dto.AutoCloseTime, out var time))
                return BadRequest(new { message = "وقت القفل غير صحيح" });

            var values = new Dictionary<string, string>
            {
                [ShiftSettingKeys.RequireOpen] = dto.RequireOpen ? "true" : "false",
                [ShiftSettingKeys.AutoCloseMode] = dto.AutoCloseMode,
                [ShiftSettingKeys.AutoCloseHours] = dto.AutoCloseHours.ToString(),
                [ShiftSettingKeys.AutoCloseTime] = time.ToString("HH:mm"),
            };

            var existing = await _context.Settings.Where(x => ShiftSettingKeys.All.Contains(x.Key)).ToListAsync();
            foreach (var (key, value) in values)
            {
                var row = existing.FirstOrDefault(x => x.Key == key);
                if (row == null) _context.Settings.Add(new Setting { Key = key, Value = value });
                else row.Value = value;
            }
            await _context.SaveChangesAsync();

            var modeText = dto.AutoCloseMode switch
            {
                ShiftSettings.ModeHours => $"بعد {ArabicText.Count(dto.AutoCloseHours, ArabicText.Hours)}",
                ShiftSettings.ModeTime => $"الساعة {time:HH:mm}",
                _ => "مقفول"
            };
            await AuditLogger.Log(_context, Name, "تعديل إعدادات الورديات",
                $"لازم وردية: {(dto.RequireOpen ? "أيوه" : "لأ")} — القفل التلقائي: {modeText}");

            return Ok(new { message = "تم حفظ إعدادات الورديات" });
        }

        // ===================== السجل =====================

        // GET api/Shifts?from=2026-11-01&to=2026-11-30&staffUserId=...
        [HttpGet]
        public async Task<IActionResult> GetList([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? staffUserId = null)
        {
            var today = GymQueries.Today;
            var f = (from ?? today.AddDays(-30)).ToDateTime(TimeOnly.MinValue);
            var t = (to ?? today).ToDateTime(TimeOnly.MinValue).AddDays(1);

            var q = _context.CashShifts.AsNoTracking().Where(s => s.OpenedAt >= f && s.OpenedAt < t);
            if (!IsManager) q = q.Where(s => s.StaffUserId == Uid);
            else if (!string.IsNullOrWhiteSpace(staffUserId)) q = q.Where(s => s.StaffUserId == staffUserId);

            var shifts = await q.OrderByDescending(s => s.OpenedAt).ToListAsync();
            var ids = shifts.Select(s => s.Id).ToList();

            // إجماليات كل وردية في 3 استعلامات بدل استعلامات لكل وردية
            var pay = await _context.Payments.Where(p => p.CashShiftId != null && ids.Contains(p.CashShiftId.Value))
                .GroupBy(p => p.CashShiftId!.Value).Select(g => new { Id = g.Key, Sum = g.Sum(x => x.Amount), Count = g.Count() })
                .ToDictionaryAsync(x => x.Id);
            var sal = await _context.ProductSales.Where(s => s.CashShiftId != null && ids.Contains(s.CashShiftId.Value))
                .GroupBy(s => s.CashShiftId!.Value).Select(g => new { Id = g.Key, Sum = g.Sum(x => x.TotalAmount), Count = g.Count() })
                .ToDictionaryAsync(x => x.Id);
            var refs = await _context.Refunds.Where(r => r.CashShiftId != null && ids.Contains(r.CashShiftId.Value))
                .GroupBy(r => r.CashShiftId!.Value).Select(g => new { Id = g.Key, Sum = g.Sum(x => x.Amount), Count = g.Count() })
                .ToDictionaryAsync(x => x.Id);

            var rows = shifts.Select(s =>
            {
                var p = pay.GetValueOrDefault(s.Id);
                var sa = sal.GetValueOrDefault(s.Id);
                var r = refs.GetValueOrDefault(s.Id);
                return new
                {
                s.Id,
                s.StaffUserId,
                s.StaffName,
                s.OpenedAt,
                s.ClosedAt,
                s.OpeningCash,
                s.CountedCash,
                s.ExpectedCash,
                s.Difference,
                s.CloseNotes,
                IsOpen = s.ClosedAt == null,
                AutoClosed = s.ClosedByName == ShiftQueries.AutoClosedBy,
                Revenue = (p?.Sum ?? 0) + (sa?.Sum ?? 0) - (r?.Sum ?? 0),
                Transactions = (p?.Count ?? 0) + (sa?.Count ?? 0),
                RefundsCount = r?.Count ?? 0,
                };
            }).ToList();

            var closed = rows.Where(x => !x.IsOpen).ToList();
            return Ok(new
            {
                IsManager,
                Staff = IsManager
                    ? await _context.CashShifts.AsNoTracking()
                        .GroupBy(s => new { s.StaffUserId, s.StaffName })
                        .Select(g => new { g.Key.StaffUserId, g.Key.StaffName })
                        .ToListAsync()
                    : null,
                Totals = new
                {
                    Shifts = rows.Count,
                    Revenue = rows.Sum(x => x.Revenue),
                    Shortage = closed.Where(x => x.Difference < 0).Sum(x => x.Difference ?? 0),
                    Surplus = closed.Where(x => x.Difference > 0).Sum(x => x.Difference ?? 0),
                    WithDifference = closed.Count(x => x.Difference != 0),
                },
                Items = rows
            });
        }

        // GET api/Shifts/{id} — تفاصيل الوردية بكل عملياتها
        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetDetails(int id)
        {
            var shift = await _context.CashShifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
            if (shift == null) return NotFound(new { message = "الوردية غير موجودة" });
            if (!CanAccess(shift)) return Forbid();

            var payments = await _context.Payments.AsNoTracking()
                .Where(p => p.CashShiftId == id)
                .Select(p => new TxRow("Payment", p.Id, p.Date, p.Amount, p.PaymentMethod,
                    p.Trainee.FirstName + " " + p.Trainee.LastName + " — " + p.Subscription.Plan.Name))
                .ToListAsync();
            var salesRaw = await _context.ProductSales.AsNoTracking()
                .Where(s => s.CashShiftId == id)
                .Select(s => new { s.Id, s.Date, s.TotalAmount, s.PaymentMethod, Names = s.Items.Select(i => i.Product.Name).ToList() })
                .ToListAsync();
            var sales = salesRaw
                .Select(s => new TxRow("Sale", s.Id, s.Date, s.TotalAmount, s.PaymentMethod, string.Join("، ", s.Names)))
                .ToList();
            var refunds = await _context.Refunds.AsNoTracking()
                .Where(r => r.CashShiftId == id)
                .Select(r => new TxRow("Refund", r.Id, r.Date, -r.Amount, r.PaymentMethod, "مرتجع — " + r.Reason))
                .ToListAsync();
            var movements = await _context.CashMovements.AsNoTracking()
                .Where(m => m.CashShiftId == id)
                .OrderBy(m => m.Date)
                .Select(m => new { m.Id, m.Type, m.Amount, m.Reason, m.Date, m.StaffName })
                .ToListAsync();

            var expenseRows = await _context.Expenses.AsNoTracking()
                .Where(e => e.CashShiftId == id)
                .Select(e => new TxRow("Expense", e.Id, e.CreatedAt, -e.Amount, e.PaymentMethod ?? "Cash",
                    "مصروف — " + e.Category + (e.Notes != null ? " (" + e.Notes + ")" : "")))
                .ToListAsync();

            var transactions = payments
                .Concat(sales)
                .Concat(refunds)
                .Concat(expenseRows)
                .OrderBy(x => x.Date)
                .Select(x => new
                {
                    x.Kind,
                    x.Id,
                    x.Date,
                    x.Amount,
                    x.PaymentMethod,
                    MethodLabel = RevenueQueries.MethodLabel(x.PaymentMethod),
                    x.Description
                });

            return Ok(new
            {
                Shift = ShiftDto(shift),
                Summary = await ShiftQueries.SummarizeAsync(_context, shift),
                Movements = movements,
                Transactions = transactions
            });
        }
    }
}
