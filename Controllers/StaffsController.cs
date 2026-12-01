using ClosedXML.Excel;
using gym.Data;
using gym.Data.Dtos;
using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace gym.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = AppRoles.Staff)]
    [RequireModule(PermissionModules.StaffPermissions)]
    public class StaffsController : ControllerBase
    {
        protected readonly AppDbContext _context;
        protected readonly UserManager<ApplicationUser> _userManager;
        private readonly IConfiguration _config;

        public StaffsController(AppDbContext context, UserManager<ApplicationUser> userManager, IConfiguration config)
        {
            _context = context;
            _userManager = userManager;
            _config = config;
        }

        private string CurrentStaffName =>
            User.StaffName();

        [HttpGet]
        public async Task<IActionResult> GetStaffs()
        {
            // حساب الأدمن الافتراضي (Seed) مش بيظهر في قايمة الموظفين
            var staffs = await _context.Staffs.AsNoTracking()
                .ExcludeSeedAdmin(_config)
                .OrderByDescending(s => s.IsActive).ThenBy(s => s.FirstName)
                .Select(s => new
                {
                    s.Id,
                    s.FirstName,
                    s.LastName,
                    s.Phone,
                    s.Type,
                    s.IsActive,
                    s.BasicSalary,
                    s.CreatedAt
                })
                .ToListAsync();
            return Ok(staffs);
        }

        public class UpdateStaffDto
        {
            public string? FirstName { get; set; }
            public string? LastName { get; set; }
            public StaffType? Type { get; set; }
            public decimal? BasicSalary { get; set; }
        }

        // PUT api/Staffs/5 — تعديل الاسم / النوع الوظيفي / الراتب الأساسي
        [HttpPut("{id:int}")]
        public async Task<IActionResult> UpdateStaff(int id, [FromBody] UpdateStaffDto dto)
        {
            var staff = await _context.Staffs.Include(s => s.User).FirstOrDefaultAsync(s => s.Id == id);
            if (staff == null || StaffQueries.IsSeedAdmin(staff, staff.User?.UserName, _config))
                return NotFound(new { message = "الموظف غير موجود" });

            if (dto.BasicSalary < 0)
                return BadRequest(new { message = "الراتب مينفعش يكون بالسالب" });
            if (dto.Type.HasValue && !Enum.IsDefined(dto.Type.Value))
                return BadRequest(new { message = "النوع الوظيفي غير صحيح" });

            var changes = new List<string>();
            if (!string.IsNullOrWhiteSpace(dto.FirstName)) staff.FirstName = dto.FirstName.Trim();
            if (!string.IsNullOrWhiteSpace(dto.LastName)) staff.LastName = dto.LastName.Trim();
            if (dto.Type.HasValue && dto.Type.Value != staff.Type)
            {
                changes.Add($"النوع: {staff.Type} → {dto.Type.Value}");
                staff.Type = dto.Type.Value;
            }
            if (dto.BasicSalary.HasValue && dto.BasicSalary.Value != staff.BasicSalary)
            {
                changes.Add($"الراتب: {staff.BasicSalary:0.##} → {dto.BasicSalary.Value:0.##}");
                staff.BasicSalary = dto.BasicSalary.Value;
            }

            await _context.SaveChangesAsync();
            if (changes.Count > 0)
                await AuditLogger.Log(_context, CurrentStaffName, "تعديل بيانات موظف",
                    $"{staff.FullName} — {string.Join("، ", changes)}");

            return Ok(new { message = "تم حفظ بيانات الموظف", staff.Id, staff.BasicSalary, staff.Type });
        }

        [HttpPost]
        public async Task<IActionResult> createStaff([FromBody] StaffDto dto)
        {
            var phone = dto.Phone?.Trim();
            if (string.IsNullOrWhiteSpace(phone))
                return BadRequest(new { message = "رقم التليفون مطلوب" });
            if (string.IsNullOrWhiteSpace(dto.FirstName) || string.IsNullOrWhiteSpace(dto.LastName))
                return BadRequest(new { message = "اكتب الاسم كامل" });
            if (dto.BasicSalary < 0)
                return BadRequest(new { message = "الراتب مينفعش يكون بالسالب" });
            if (!Enum.IsDefined(dto.Type))
                return BadRequest(new { message = "النوع الوظيفي غير صحيح" });

            if (await _userManager.FindByNameAsync(phone) != null)
                return Conflict(new { message = "رقم التليفون مستخدم بالفعل" });

            await using var tx = await _context.Database.BeginTransactionAsync();
            var tempPassword = PasswordHelper.GenerateTemp();
            var user = new ApplicationUser
            {
                UserName = phone,
                PasswordHash = tempPassword,
                Email = phone + "@gmail.com",
                MustChangePassword = true,
            };
            var result = await _userManager.CreateAsync(user, tempPassword);
            if (!result.Succeeded)
                return BadRequest(new { message = string.Join(", ", result.Errors.Select(e => e.Description)) });

            var addedRole = await _userManager.AddToRoleAsync(user, AppRoles.Staff);
            if (!addedRole.Succeeded)
                return BadRequest(new { message = string.Join(", ", addedRole.Errors.Select(e => e.Description)) });

            var addStaff = new StaffProfile
            {
                FirstName = dto.FirstName.Trim(),
                LastName = dto.LastName.Trim(),
                Phone = phone,
                UserId = user.Id,
                Type = dto.Type,
                BasicSalary = dto.BasicSalary,   // كان مش بيتسجل فالراتب بيتحفظ 0
                CreatedAt = AppClock.Now,
            };

            _context.Staffs.Add(addStaff);
            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            return Ok(new
            {
                staffId = addStaff.Id,
                message = "تم تسجيل الموظف بنجاح",
                userName = phone,
                tempPassword
            });

        }

        [HttpPost("{id}/active")]
        public async Task<IActionResult> activeUnActiveStaff(int id)
        {
            var staff = await _context.Staffs.Include(s => s.User).FirstOrDefaultAsync(s => s.Id == id);
            if (staff == null || StaffQueries.IsSeedAdmin(staff, staff.User?.UserName, _config))
            {
                return NotFound(new { message = "الموظف غير موجود" });
            }

            staff.IsActive = !staff.IsActive;
            // إيقاف الموظف لازم يمنع دخوله فعلًا: تسجيل الدخول بيفحص حساب المستخدم نفسه
            if (staff.User != null) staff.User.IsActive = staff.IsActive;
            await _context.SaveChangesAsync();
            // الجلسة المفتوحة عنده تتقفل فورًا (مش بعد ما التوكن ينتهي)
            if (staff.User != null) gym.Services.SessionValidator.Invalidate(HttpContext, staff.User.Id);

            var message = staff.IsActive ? "تم تفعيل الموظف" : "تم إيقاف الموظف";

            return Ok(new
            {
                message,
                staff.Id,
                staff.IsActive
            });
        }

        // ===================== استرداد الداتا من Excel =====================
        // ترتيب الأعمدة (الصف الأول عناوين):
        //  1 الاسم الأول | 2 الاسم الأخير | 3 التليفون | 4 رقم الكارت | 5 تاريخ الميلاد | 6 النوع (ذكر/أنثى أو 0/1)
        //  7 الباقة | 8 المدة بالشهور | 9 بداية الاشتراك | 10 نهاية الاشتراك | 11 عدد الحصص
        //  12 سعر الاشتراك | 13 المدفوع | 14 المتبقي | 15 ملاحظات | 16 طريقة الدفع (اختياري) | 17 الحصص المتبقية (اختياري)
        private static readonly string[] ImportHeaders =
        {
            "الاسم الأول", "الاسم الأخير", "التليفون", "رقم الكارت", "تاريخ الميلاد", "النوع (ذكر/أنثى)",
            "الباقة", "المدة (شهور)", "بداية الاشتراك", "نهاية الاشتراك", "عدد الحصص",
            "سعر الاشتراك", "المدفوع", "المتبقي", "ملاحظات", "طريقة الدفع", "الحصص المتبقية"
        };

        // GET api/Staffs/import-template — نموذج الإكسيل بالأعمدة الصح + صف مثال
        [HttpGet("import-template")]
        public IActionResult DownloadImportTemplate()
        {
            using var wb = new XLWorkbook();
            wb.RightToLeft = true;
            var ws = wb.Worksheets.Add("العملاء");
            ws.RightToLeft = true;

            for (var i = 0; i < ImportHeaders.Length; i++)
                ws.Cell(1, i + 1).Value = ImportHeaders[i];
            var header = ws.Range(1, 1, 1, ImportHeaders.Length);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF0FF");

            // التليفون والكارت نص عشان الصفر اللي على الشمال ما يضيعش
            ws.Column(3).Style.NumberFormat.Format = "@";
            ws.Column(4).Style.NumberFormat.Format = "@";
            foreach (var c in new[] { 5, 9, 10 })
                ws.Column(c).Style.DateFormat.Format = "yyyy-mm-dd";

            var today = AppClock.TodayDate;
            ws.Cell(2, 1).Value = "أحمد";
            ws.Cell(2, 2).Value = "محمد";
            ws.Cell(2, 3).Value = "01012345678";
            ws.Cell(2, 4).Value = "1001";
            ws.Cell(2, 5).Value = new DateTime(2000, 1, 15);
            ws.Cell(2, 6).Value = "ذكر";
            ws.Cell(2, 7).Value = "شهري";
            ws.Cell(2, 8).Value = 1;
            ws.Cell(2, 9).Value = today.ToDateTime(TimeOnly.MinValue);
            ws.Cell(2, 10).Value = today.AddMonths(1).ToDateTime(TimeOnly.MinValue);
            ws.Cell(2, 11).Value = 12;
            ws.Cell(2, 12).Value = 500;
            ws.Cell(2, 13).Value = 300;
            ws.Cell(2, 14).Value = 200;
            ws.Cell(2, 15).Value = "مثال — امسح الصف ده";
            ws.Cell(2, 16).Value = "كاش";
            ws.Cell(2, 17).Value = 12;

            var notes = wb.Worksheets.Add("تعليمات");
            notes.RightToLeft = true;
            var tips = new[]
            {
                "الاسم الأول والأخير مطلوبين، وباقي الأعمدة اختيارية.",
                "لو العميل موجود بنفس رقم الكارت أو التليفون بيتحدّث ومش بيتكرر.",
                "لو نفس الاشتراك (نفس الباقة ونفس تاريخ البداية) متسجل قبل كده بيتخطّى — فتقدر ترفع الملف تاني من غير تكرار.",
                "المتبقي = سعر الاشتراك - المدفوع. لو كتبت المتبقي، سعر الاشتراك بيتحسب = المدفوع + المتبقي.",
                "الدفعة بتتسجل بتاريخ بداية الاشتراك (مش النهارده) عشان تقارير الإيراد تفضل صح، ومش بتدخل في درج الوردية.",
                "طريقة الدفع: كاش / فيزا / فودافون كاش / تحويل — لو فاضية تبقى كاش.",
                "النوع: ذكر أو أنثى (أو 0 للذكر و 1 للأنثى).",
                "التواريخ: صيغة تاريخ في الإكسيل أو مكتوبة yyyy-mm-dd أو dd/mm/yyyy.",
            };
            for (var i = 0; i < tips.Length; i++) notes.Cell(i + 1, 1).Value = tips[i];
            notes.Column(1).Width = 110;

            ws.Columns().AdjustToContents(10.0, 40.0);

            using var stream = new MemoryStream();
            wb.SaveAs(stream);
            return File(stream.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "trainees_import_template.xlsx");
        }

        private class ImportRow
        {
            public int RowNumber { get; set; }
            public string FirstName { get; set; } = "";
            public string LastName { get; set; } = "";
            public string Phone { get; set; } = "";
            public string CardNumber { get; set; } = "";
            public DateOnly? BirthDate { get; set; }
            public byte? Gender { get; set; }
            public string PlanName { get; set; } = "";
            public int DurationMonths { get; set; }
            public DateOnly StartDate { get; set; }
            public DateOnly? EndDate { get; set; }
            public int? TotalSessions { get; set; }
            public int? RemainingSessions { get; set; }
            public decimal? Price { get; set; }
            public decimal Paid { get; set; }
            public decimal? Remaining { get; set; }
            public string Notes { get; set; } = "";
            public string PaymentMethod { get; set; } = "Cash";
        }

        [HttpPost("import-data")]
        [Authorize(Roles = AppRoles.Staff)]
        [RequireModule(PermissionModules.StaffPermissions)]
        [RequestSizeLimit(20 * 1024 * 1024)]
        public async Task<IActionResult> ImportTraineesFromExcel(IFormFile file)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "يرجى رفع ملف Excel صالح." });

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (extension != ".xlsx")
                return BadRequest(new { message = "يرجى رفع ملف بصيغة .xlsx فقط." });

            var errors = new List<string>();   // صفوف اتخطت
            var warnings = new List<string>(); // صفوف اتسجلت بس فيها ملاحظة

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream);
            stream.Position = 0;

            XLWorkbook workbook;
            try { workbook = new XLWorkbook(stream); }
            catch { return BadRequest(new { message = "الملف مش Excel صالح أو تالف." }); }

            using var workbookScope = workbook;
            var worksheet = workbook.Worksheets.FirstOrDefault();
            if (worksheet == null)
                return BadRequest(new { message = "الملف لا يحتوي على أي ورقة عمل." });

            var usedRows = worksheet.RangeUsed()?.RowsUsed().Skip(1).ToList(); // تخطي صف العناوين
            if (usedRows == null || usedRows.Count == 0)
                return BadRequest(new { message = "الملف فارغ." });

            var today = AppClock.TodayDate;

            // ===== 1) قراءة وفحص كل الصفوف الأول =====
            var parsed = new List<ImportRow>();
            foreach (var row in usedRows)
            {
                var n = row.RowNumber();
                var firstName = CellText(row.Cell(1));
                var lastName = CellText(row.Cell(2));
                if (string.IsNullOrWhiteSpace(firstName) && string.IsNullOrWhiteSpace(lastName))
                    continue; // صف فاضي

                if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
                {
                    errors.Add($"الصف {n}: يجب إدخال الاسم الأول والأخير.");
                    continue;
                }

                var duration = ReadInt(row.Cell(8)) is int dur && dur > 0 ? dur : 1;
                var start = ReadDate(row.Cell(9)) ?? today;
                var end = ReadDate(row.Cell(10));
                if (end.HasValue && end.Value < start)
                {
                    errors.Add($"الصف {n} ({firstName} {lastName}): نهاية الاشتراك قبل بدايته.");
                    continue;
                }

                var paid = ReadDecimal(row.Cell(13)) ?? 0m;
                var price = ReadDecimal(row.Cell(12));
                var remaining = ReadDecimal(row.Cell(14));
                if (paid < 0 || price < 0 || remaining < 0)
                {
                    errors.Add($"الصف {n} ({firstName} {lastName}): مبالغ بالسالب.");
                    continue;
                }

                parsed.Add(new ImportRow
                {
                    RowNumber = n,
                    FirstName = firstName,
                    LastName = lastName,
                    Phone = NormalizePhone(CellText(row.Cell(3))),
                    CardNumber = CellText(row.Cell(4)),
                    BirthDate = ReadDate(row.Cell(5)),
                    Gender = CellText(row.Cell(6)) is { Length: > 0 } g ? ParseGender(g) : null,
                    PlanName = CellText(row.Cell(7)) is { Length: > 0 } pn ? pn : "اشتراك أساسي",
                    DurationMonths = duration,
                    StartDate = start,
                    EndDate = end,
                    TotalSessions = ReadInt(row.Cell(11)) is int ts && ts > 0 ? ts : null,
                    Price = price,
                    Paid = paid,
                    Remaining = remaining,
                    Notes = CellText(row.Cell(15)),
                    PaymentMethod = ParsePaymentMethod(CellText(row.Cell(16))),
                    RemainingSessions = ReadInt(row.Cell(17)) is int rs && rs >= 0 ? rs : null,
                });
            }

            if (parsed.Count == 0)
                return BadRequest(new { message = "مفيش صفوف صالحة للاستيراد.", errors });

            // ===== 2) الحفظ — بترتيب تاريخ البداية عشان التجديد يتعرف صح في التقارير =====
            var plansCache = (await _context.Plans.ToListAsync())
                .GroupBy(p => p.Name.Trim().ToLower())
                .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.IsActive).First());

            var existingTrainees = await _context.Trainees.ToListAsync();
            var byCard = existingTrainees
                .Where(t => !string.IsNullOrWhiteSpace(t.CardNumber))
                .GroupBy(t => t.CardNumber!.Trim().ToLower())
                .ToDictionary(g => g.Key, g => g.First());
            var byPhone = existingTrainees
                .Where(t => !string.IsNullOrWhiteSpace(t.Phone))
                .GroupBy(t => NormalizePhone(t.Phone!))
                .ToDictionary(g => g.Key, g => g.First());

            var existingIds = existingTrainees.Select(t => t.Id).ToHashSet();
            var updatedIds = new HashSet<int>();
            var staffName = CurrentStaffName;
            int createdTrainees = 0, createdSubs = 0, createdPayments = 0, skipped = 0;
            decimal totalPaid = 0, totalRemaining = 0;

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                foreach (var r in parsed.OrderBy(x => x.StartDate).ThenBy(x => x.RowNumber))
                {
                    var label = $"الصف {r.RowNumber} ({r.FirstName} {r.LastName})";

                    // --- الباقة ---
                    var planKey = r.PlanName.Trim().ToLower();
                    if (!plansCache.TryGetValue(planKey, out var plan))
                    {
                        plan = new Plan
                        {
                            Name = r.PlanName.Trim(),
                            DurationInMonths = r.DurationMonths,
                            Price = r.Price ?? (r.Remaining.HasValue ? r.Paid + r.Remaining.Value : 0m),
                            TotalSessions = r.TotalSessions,
                            IsActive = true
                        };
                        _context.Plans.Add(plan);
                        await _context.SaveChangesAsync();
                        plansCache[planKey] = plan;
                        warnings.Add($"{label}: الباقة \"{plan.Name}\" مكانتش موجودة واتعملت.");
                    }

                    // --- العميل: بالكارت، وبعدين بالتليفون ---
                    var cardKey = r.CardNumber.Trim().ToLower();
                    Trainee? trainee = null;
                    if (cardKey.Length > 0) byCard.TryGetValue(cardKey, out trainee);
                    if (trainee == null && r.Phone.Length > 0) byPhone.TryGetValue(r.Phone, out trainee);

                    if (trainee != null)
                    {
                        if (existingIds.Contains(trainee.Id)) updatedIds.Add(trainee.Id);
                        trainee.FirstName = r.FirstName;
                        trainee.LastName = r.LastName;
                        if (r.Phone.Length > 0) trainee.Phone = r.Phone;
                        if (cardKey.Length > 0 && string.IsNullOrWhiteSpace(trainee.CardNumber))
                        {
                            trainee.CardNumber = r.CardNumber.Trim();
                            byCard[cardKey] = trainee;
                        }
                        // الخانات الفاضية في الإكسيل ما تمسحش البيانات الموجودة
                        if (r.BirthDate.HasValue) trainee.BirthDate = r.BirthDate.Value;
                        if (r.Gender.HasValue) trainee.Gender = r.Gender.Value;
                        trainee.IsActive = true;
                    }
                    else
                    {
                        trainee = new Trainee
                        {
                            FirstName = r.FirstName,
                            LastName = r.LastName,
                            Phone = r.Phone.Length > 0 ? r.Phone : null,
                            CardNumber = cardKey.Length > 0 ? r.CardNumber.Trim() : null,
                            BirthDate = r.BirthDate ?? today.AddYears(-20),
                            Gender = r.Gender ?? 0,
                            IsActive = true,
                            CreatedAt = AppClock.Now
                        };
                        _context.Trainees.Add(trainee);
                        await _context.SaveChangesAsync();
                        createdTrainees++;
                        if (cardKey.Length > 0) byCard[cardKey] = trainee;
                        if (r.Phone.Length > 0) byPhone[r.Phone] = trainee;
                    }

                    // --- منع التكرار: نفس الباقة ونفس تاريخ البداية متسجلين قبل كده ---
                    var duplicate = await _context.Subscriptions.AnyAsync(s =>
                        s.TraineeId == trainee.Id && s.PlanId == plan.Id && s.StartDate == r.StartDate);
                    if (duplicate)
                    {
                        skipped++;
                        warnings.Add($"{label}: الاشتراك ده متسجل قبل كده — اتخطّى.");
                        await _context.SaveChangesAsync();
                        continue;
                    }

                    // --- السعر والمتبقي ---
                    // المتبقي = السعر - المدفوع (نفس طريقة حساب المتأخرات في السيستم)
                    decimal price;
                    if (r.Remaining.HasValue)
                    {
                        price = r.Paid + r.Remaining.Value;
                        if (r.Price.HasValue && r.Price.Value != price)
                            warnings.Add($"{label}: السعر {r.Price.Value:0.##} لا يساوي المدفوع + المتبقي ({price:0.##}) — اتسجل السعر {price:0.##} عشان المتبقي يفضل صح.");
                    }
                    else
                    {
                        price = r.Price.HasValue && r.Price.Value > 0 ? r.Price.Value : plan.Price;
                    }
                    if (r.Paid > price)
                    {
                        warnings.Add($"{label}: المدفوع ({r.Paid:0.##}) أكبر من السعر ({price:0.##}) — السعر اتسجل = المدفوع.");
                        price = r.Paid;
                    }

                    var totalSessions = r.TotalSessions ?? plan.TotalSessions;
                    var remainingSessions = r.RemainingSessions.HasValue && totalSessions.HasValue
                        ? Math.Min(r.RemainingSessions.Value, totalSessions.Value)
                        : totalSessions;

                    var subscription = new Subscription
                    {
                        TraineeId = trainee.Id,
                        PlanId = plan.Id,
                        StartDate = r.StartDate,
                        EndDate = r.EndDate ?? r.StartDate.AddMonths(r.DurationMonths),
                        Price = price,
                        TotalSessions = totalSessions,
                        RemainingSessions = remainingSessions
                    };
                    _context.Subscriptions.Add(subscription);
                    await _context.SaveChangesAsync();
                    createdSubs++;

                    // --- الدفعة: بس لو فيه مبلغ مدفوع فعلًا (المتبقي بيتحسب من السعر) ---
                    if (r.Paid > 0)
                    {
                        _context.Payments.Add(new Payment
                        {
                            TraineeId = trainee.Id,
                            SubscriptionId = subscription.Id,
                            Amount = r.Paid,
                            RemainingBalance = price - r.Paid,
                            // بتاريخ بداية الاشتراك (مش تاريخ الاستيراد) عشان الإيراد يتحسب في شهره
                            Date = r.StartDate <= today
                                ? r.StartDate.ToDateTime(new TimeOnly(12, 0))
                                : AppClock.Now,
                            PaymentMethod = r.PaymentMethod,
                            StaffName = staffName,
                            Notes = string.IsNullOrWhiteSpace(r.Notes) ? "استيراد من Excel" : r.Notes,
                            CashShiftId = null // داتا قديمة — مش جزء من درج أي وردية
                        });
                        createdPayments++;
                    }

                    totalPaid += r.Paid;
                    totalRemaining += price - r.Paid;
                    await _context.SaveChangesAsync();
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                var innerMessage = ex.InnerException?.InnerException?.Message
                                   ?? ex.InnerException?.Message
                                   ?? ex.Message;

                return StatusCode(500, new
                {
                    message = "حدث خطأ أثناء استيراد البيانات ومحدش اتسجل — صلّح الملف وارفعه تاني.",
                    detail = innerMessage
                });
            }

            await AuditLogger.Log(_context, staffName, "استيراد عملاء من Excel",
                $"{ArabicText.Count(createdSubs, ArabicText.Subscriptions)}، {ArabicText.Count(createdPayments, ArabicText.Payments)}، مدفوع {totalPaid:0.##}، متبقي {totalRemaining:0.##}");

            return Ok(new
            {
                message = $"تم استيراد {ArabicText.Count(createdSubs, ArabicText.Subscriptions)} (جديد: {ArabicText.Count(createdTrainees, ArabicText.Members)}) بنجاح.",
                importedCount = createdSubs,
                createdTrainees,
                updatedTrainees = updatedIds.Count,
                createdSubscriptions = createdSubs,
                createdPayments,
                skipped,
                totalPaid,
                totalRemaining,
                errors,
                warnings
            });
        }

        // ===== قراءة الخلايا =====

        // النص من غير ما الأرقام تبوظ (التليفون/الكارت المتسجلين كأرقام بيطلعوا من غير كسور أو 1E+10)
        private static string CellText(IXLCell cell)
        {
            if (cell.IsEmpty()) return "";
            if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var d))
                return Math.Abs(d % 1) < 1e-9 ? ((long)Math.Round(d)).ToString(System.Globalization.CultureInfo.InvariantCulture) : d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return NormalizeDigits(cell.GetFormattedString().Trim());
        }

        // الأرقام العربية/الفارسية → إنجليزي
        private static string NormalizeDigits(string s)
        {
            var chars = s.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] >= '\u0660' && chars[i] <= '\u0669') chars[i] = (char)('0' + chars[i] - '\u0660');
                else if (chars[i] >= '\u06F0' && chars[i] <= '\u06F9') chars[i] = (char)('0' + chars[i] - '\u06F0');
            }
            return new string(chars);
        }

        // 1012345678 (الصفر اتشال في الإكسيل) → 01012345678 ، وبيشيل المسافات والشرط
        private static string NormalizePhone(string raw)
        {
            var digits = new string(NormalizeDigits(raw ?? "").Where(c => char.IsDigit(c) || c == '+').ToArray());
            if (digits.StartsWith("+20")) digits = "0" + digits[3..];
            else if (digits.StartsWith("0020")) digits = "0" + digits[4..];
            else if (digits.Length == 12 && digits.StartsWith("20")) digits = "0" + digits[2..];
            if (digits.Length == 10 && digits.StartsWith("1")) digits = "0" + digits;
            return digits;
        }

        private static decimal? ReadDecimal(IXLCell cell)
        {
            if (cell.IsEmpty()) return null;
            if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var d)) return (decimal)d;
            var text = NormalizeDigits(cell.GetString()).Replace(",", "").Replace("٫", ".").Trim();
            text = new string(text.Where(c => char.IsDigit(c) || c == '.' || c == '-').ToArray());
            return decimal.TryParse(text, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
        }

        private static int? ReadInt(IXLCell cell) =>
            ReadDecimal(cell) is decimal d ? (int)Math.Round(d) : null;

        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "yyyy/MM/dd", "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy",
            "M/d/yyyy", "yyyy-MM-dd HH:mm:ss", "d/M/yyyy HH:mm:ss", "M/d/yyyy h:mm:ss tt"
        };

        private static DateOnly? ReadDate(IXLCell cell)
        {
            if (cell.IsEmpty()) return null;
            if (cell.DataType == XLDataType.DateTime && cell.TryGetValue<DateTime>(out var dt))
                return DateOnly.FromDateTime(dt);
            // تاريخ متخزن كرقم (OLE date)
            if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var oa) && oa > 10000 && oa < 100000)
                return DateOnly.FromDateTime(DateTime.FromOADate(oa));

            var text = NormalizeDigits(cell.GetString()).Trim();
            if (DateTime.TryParseExact(text, DateFormats, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var exact))
                return DateOnly.FromDateTime(exact);
            if (DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var any))
                return DateOnly.FromDateTime(any);
            return null;
        }

        private static byte ParseGender(string raw)
        {
            var v = (raw ?? "").Trim().ToLower();
            return v switch
            {
                "1" or "أنثى" or "انثى" or "أنثي" or "انثي" or "بنت" or "بنات" or "f" or "female" => 1,
                _ => 0 // ذكر / 0 / فاضي
            };
        }

        private static string ParsePaymentMethod(string raw)
        {
            var v = (raw ?? "").Trim().ToLower().Replace(" ", "");
            if (v.Contains("فودافون") || v.Contains("vodafone") || v.Contains("محفظ")) return "VodafoneCash";
            if (v.Contains("فيزا") || v.Contains("visa") || v.Contains("كارت") || v.Contains("card")) return "Visa";
            if (v.Contains("تحويل") || v.Contains("transfer") || v.Contains("انستا") || v.Contains("instapay")) return "Transfer";
            return "Cash";
        }
    }
}
