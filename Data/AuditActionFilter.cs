using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using System.Reflection;

namespace gym.Data
{
    /// <summary>الأكشن ده (أو الكنترولر كله) مش بيتسجل في سجل العمليات (زي رسايل الشات).</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public class SkipAuditAttribute : Attribute { }

    /// <summary>
    /// سجل عمليات شامل: أي عملية بتغيّر داتا (POST/PUT/DELETE) ونجحت بتتسجل تلقائي بالموظف والوقت والتفاصيل.
    /// لو الأكشن نفسه كتب سجل مفصّل بـ AuditLogger (AuditWritten = true) الفلتر ما بيكررهوش.
    /// </summary>
    public class AuditActionFilter : IAsyncActionFilter
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<AuditActionFilter> _logger;

        public AuditActionFilter(IServiceScopeFactory scopeFactory, ILogger<AuditActionFilter> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        // أسماء العمليات بالعربي (Controller.Action)
        private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Attendances.ScanCard"] = "تسجيل حضور بالكارت",
            ["Attendances.ManualCheckIn"] = "تسجيل حضور يدوي",
            ["Attendances.Cancel"] = "إلغاء حضور",
            ["Auth.ChangePassword"] = "تغيير كلمة السر",
            ["Captains.AssignTrainee"] = "إضافة متدرب للكابتن",
            ["Captains.UnassignTrainee"] = "شيل متدرب من الكابتن",
            ["Captains.SaveTrainingPlan"] = "حفظ خطة تدريب",
            ["Captains.SaveNutritionPlan"] = "حفظ خطة تغذية",
            ["Captains.AddMeasurement"] = "تسجيل قياسات جسم",
            ["EmployeeSalaryAdjustments.AddBounsAndDiscounts"] = "إضافة مكافأة/خصم لموظف",
            ["EmployeeSalaryAdjustments.PaySalary"] = "صرف راتب",
            ["Exercises.Create"] = "إضافة تمرين",
            ["Exercises.Update"] = "تعديل تمرين",
            ["Exercises.Delete"] = "حذف تمرين",
            ["GymSchedule.Add"] = "إضافة موعد في جدول الجيم",
            ["GymSchedule.Delete"] = "حذف موعد من جدول الجيم",
            ["Machines.createMachine"] = "إضافة جهاز",
            ["Machines.UpdateMachine"] = "تعديل جهاز",
            ["Machines.MakeMaintenance"] = "تسجيل صيانة جهاز",
            ["Membership.UpdateSettings"] = "تعديل إعدادات المتابعة",
            ["Membership.AddFollowUp"] = "تسجيل متابعة عميل",
            ["Parents.CreateParent"] = "إضافة ولي أمر",
            ["PaymentRequests.CreatePaymentRequest"] = "طلب سداد من ولي أمر",
            ["Payments.ApprovePaymentRequest"] = "قبول طلب سداد",
            ["Payments.RejectPaymentRequest"] = "رفض طلب سداد",
            ["Plans.UpdatePlan"] = "تعديل باقة",
            ["Plans.DeletePlan"] = "إيقاف باقة",
            ["Products.Create"] = "إضافة منتج",
            ["Products.Update"] = "تعديل منتج",
            ["Products.Sell"] = "بيع منتجات",
            ["Reports.Export"] = "تصدير تقرير",
            ["Settings.UpdateSettings"] = "تعديل إعدادات الجيم",
            ["Settings.UploadLogo"] = "تغيير لوجو الجيم",
            ["Staffs.createStaff"] = "إضافة موظف",
            ["Staffs.activeUnActiveStaff"] = "تفعيل/إيقاف موظف",
            ["Staffs.ImportTraineesFromExcel"] = "استيراد عملاء من Excel",
            ["Templates.Delete"] = "حذف قالب تدريب",
            ["Trainees.AssignCardNumber"] = "تعيين رقم كارت",
            ["Trainees.CreateTrainee"] = "تسجيل عميل جديد",
            ["Trainees.UpdateTrainee"] = "تعديل بيانات عميل",
            ["Trainees.UploadPhoto"] = "رفع صورة عميل",
            ["Trainees.DeletePhoto"] = "حذف صورة عميل",
            ["Trainees.ChooseCaptain"] = "اختيار كابتن (العميل)",
            ["Trainees.SubmitIntake"] = "استبيان العميل",
        };

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var executed = await next();

            try
            {
                var http = context.HttpContext;
                var method = http.Request.Method;
                if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)) return;
                if (executed.Exception != null && !executed.ExceptionHandled) return;
                if (http.User.Identity?.IsAuthenticated != true) return;
                if (context.ActionDescriptor.EndpointMetadata.OfType<SkipAuditAttribute>().Any()) return;

                var status = executed.Result is IStatusCodeActionResult sc ? sc.StatusCode ?? 200 : 200;
                if (status < 200 || status >= 300) return;

                // الأكشن كتب سجل مفصّل بنفسه
                var requestDb = http.RequestServices.GetService<AppDbContext>();
                if (requestDb?.AuditWritten == true) return;

                var cad = context.ActionDescriptor as ControllerActionDescriptor;
                var key = cad != null ? $"{cad.ControllerName}.{cad.ActionName}" : "";
                var action = Labels.TryGetValue(key, out var label) ? label : $"{method} {http.Request.Path}";

                var staffName = http.User.StaffName();

                var details = new List<string>();
                foreach (var name in new[] { "id", "traineeId", "childId", "captainId", "exerciseId" })
                    if (context.RouteData.Values.TryGetValue(name, out var v) && v != null)
                        details.Add($"{name}: {v}");
                var message = ReadMessage(executed.Result);
                if (!string.IsNullOrWhiteSpace(message)) details.Insert(0, message!);

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                db.AuditLogs.Add(new Models.AuditLog
                {
                    StaffName = staffName.Length > 0 ? staffName : "—",
                    Action = action,
                    Details = details.Count > 0 ? Truncate(string.Join(" — ", details), 1000) : null,
                    Time = AppClock.Now
                });
                await db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                // السجل ما يوقعش العملية نفسها
                _logger.LogWarning(ex, "Audit log failed");
            }
        }

        // بيقرا message من الرد (new { message = "..." }) لو موجودة
        private static string? ReadMessage(IActionResult? result)
        {
            if (result is not ObjectResult { Value: { } value }) return null;
            if (value is string s) return s;
            var prop = value.GetType().GetProperty("message", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            return prop?.GetValue(value)?.ToString();
        }

        private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
    }
}
