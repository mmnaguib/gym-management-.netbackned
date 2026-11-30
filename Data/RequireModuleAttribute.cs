using gym.Eums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Security.Claims;
using System.Text.Json;

namespace gym.Data
{
    /// <summary>
    /// بيتحقق من صلاحية نوع الموظف على موديول (الصلاحيات جاية من claim "permissions" في التوكن).
    ///
    ///   [RequireModule(PermissionModules.Trainees)]                         → أي قيمة غير Denied
    ///   [RequireModule(PermissionModules.Trainees, PermissionModules.Payments)] → يكفي موديول واحد منهم
    ///   [RequireModule(PermissionModules.Plans, FullAccess = true)]        → لازم Allowed بالظبط
    ///                                                                       (ViewOnly / ViewRenew / OwnOnly مش كفاية)
    ///
    /// - لو الأكشن عليه [RequireModule] خاص بيه، بيتجاهل اللي على مستوى الكنترولر (override).
    /// - [AllowAnonymous] أو [SkipModuleCheck] على الأكشن بيعدّوا الفحص ده خالص
    ///   (مثلاً endpoints المتدرب وولي الأمر اللي مالهمش صلاحيات موديولات).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public class RequireModuleAttribute : Attribute, IAsyncAuthorizationFilter
    {
        public string[] Modules { get; }

        /// <summary>لو true: لازم تكون القيمة Allowed (لعمليات الإضافة/التعديل/الحذف).</summary>
        public bool FullAccess { get; set; }

        public RequireModuleAttribute(params string[] modules)
        {
            if (modules == null || modules.Length == 0 || modules.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("RequireModule needs at least one module name.", nameof(modules));

            foreach (var m in modules)
                if (!PermissionDomains.AllowedValues.ContainsKey(m))
                    throw new ArgumentException($"Unknown permission module: {m}", nameof(modules));

            Modules = modules;
        }

        public Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var metadata = context.ActionDescriptor.EndpointMetadata;
            if (metadata.OfType<IAllowAnonymous>().Any() || metadata.OfType<SkipModuleCheckAttribute>().Any())
                return Task.CompletedTask;

            if (IsOverriddenByAction(context))
                return Task.CompletedTask;

            var user = context.HttpContext.User;
            if (user.Identity?.IsAuthenticated != true)
            {
                context.Result = new UnauthorizedResult();
                return Task.CompletedTask;
            }

            // مفيش claim صلاحيات أصلاً (مستخدم مش Staff) => كل الموديولات Denied
            var perms = ModulePermissions.Read(user);

            string? granted = null;
            var hasViewOnly = false;
            foreach (var module in Modules)
            {
                var value = perms.TryGetValue(module, out var v) ? v : ModulePermissions.Denied;
                if (value == ModulePermissions.Denied) continue;

                if (FullAccess && value != ModulePermissions.Allowed)
                {
                    hasViewOnly = true;
                    continue;
                }

                granted = value;
                break;
            }

            if (granted == null)
            {
                context.Result = new ObjectResult(new
                {
                    message = hasViewOnly
                        ? "صلاحيتك على هذا القسم لا تسمح بالتعديل"
                        : "ليس لديك صلاحية الوصول لهذا القسم"
                })
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
                return Task.CompletedTask;
            }

            context.HttpContext.Items["ModulePermission"] = granted;
            return Task.CompletedTask;
        }

        // الـ attribute اللي على الكنترولر بيسيب القرار للي على الأكشن لو موجود
        private bool IsOverriddenByAction(AuthorizationFilterContext context)
        {
            var filters = context.ActionDescriptor.FilterDescriptors;
            var mine = filters.FirstOrDefault(f => ReferenceEquals(f.Filter, this));
            if (mine == null || mine.Scope >= FilterScope.Action) return false;

            return filters.Any(f => f.Scope >= FilterScope.Action && f.Filter is RequireModuleAttribute);
        }
    }

    /// <summary>يعدّي الأكشن من فحص RequireModule اللي على الكنترولر (للـ endpoints الخاصة بالمتدرب/ولي الأمر).</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public class SkipModuleCheckAttribute : Attribute { }

    public static class ModulePermissions
    {
        public const string Allowed = "Allowed";
        public const string Denied = "Denied";
        public const string ViewOnly = "ViewOnly";
        public const string OwnOnly = "OwnOnly";
        public const string ViewRenew = "ViewRenew";

        public static Dictionary<string, string> Read(ClaimsPrincipal user)
        {
            var claim = user.FindFirst("permissions")?.Value;
            if (string.IsNullOrEmpty(claim)) return new();
            Dictionary<string, string> perms;
            try { perms = JsonSerializer.Deserialize<Dictionary<string, string>>(claim) ?? new(); }
            catch { return new(); }

            // توكن اتعمل قبل فصل الموديولات الجديدة → الموديول الناقص ياخد قيمة الموديول اللي كان بيغطيه
            foreach (var (child, parent) in PermissionDomains.InheritsFrom)
            {
                if (perms.ContainsKey(child) || !perms.TryGetValue(parent, out var pv)) continue;
                perms[child] = pv == Denied ? Denied
                    : PermissionDomains.AllowedValues[child].Contains(pv) ? pv
                    : pv == Allowed ? Allowed
                    : PermissionDomains.AllowedValues[child].Contains(ViewOnly) ? ViewOnly : Allowed;
            }
            return perms;
        }

        /// <summary>قيمة صلاحية موديول معيّن للمستخدم الحالي (Denied لو مش موجودة).</summary>
        public static string GetModulePermission(this ClaimsPrincipal user, string module) =>
            Read(user).TryGetValue(module, out var v) ? v : Denied;
    }
}
