namespace gym.Eums
{
    public static class PermissionModules
    {
        public const string Dashboard = "Dashboard";
        public const string Attendance = "Attendance";
        public const string Trainees = "Trainees";
        public const string NewTrainee = "NewTrainee";
        public const string Plans = "Plans";
        public const string Payments = "Payments";
        public const string Reports = "Reports";
        public const string TrainingPlans = "TrainingPlans";
        public const string ExerciseLibrary = "ExerciseLibrary";
        public const string StaffPermissions = "StaffPermissions";
        public const string Settings = "Settings";
        public const string Expenses = "Expenses";

        // موديولات كانت متغطية بصلاحيات تانية (المدفوعات / الموظفين) واتفصلت عشان تتحكم فيها لوحدها
        public const string Shifts = "Shifts";
        public const string Products = "Products";
        public const string Refunds = "Refunds";
        public const string Offers = "Offers";
        public const string FollowUps = "FollowUps";
        public const string Machines = "Machines";
        public const string Salaries = "Salaries";
        public const string AuditLog = "AuditLog";
        public const string Leads = "Leads";

    }

    public class PermissionDomains
    {
        public static readonly Dictionary<string, string[]> AllowedValues = new()
        {
            [PermissionModules.Dashboard] = new[] { "Allowed", "Denied" },
            [PermissionModules.Attendance] = new[] { "Allowed", "ViewOnly", "Denied" },
            [PermissionModules.Trainees] = new[] { "Allowed", "OwnOnly", "Denied" },
            [PermissionModules.NewTrainee] = new[] { "Allowed", "Denied" },
            [PermissionModules.Plans] = new[] { "Allowed", "ViewRenew", "Denied" },
            [PermissionModules.Payments] = new[] { "Allowed", "Denied" },
            [PermissionModules.Reports] = new[] { "Allowed", "OwnOnly", "Denied" },
            [PermissionModules.TrainingPlans] = new[] { "Allowed", "Denied" },
            [PermissionModules.ExerciseLibrary] = new[] { "Allowed", "Denied" },
            [PermissionModules.StaffPermissions] = new[] { "Allowed", "Denied" },
            [PermissionModules.Settings] = new[] { "Allowed", "Denied" },
            [PermissionModules.Expenses] = new[] { "Allowed", "Denied" },
            [PermissionModules.Shifts] = new[] { "Allowed", "Denied" },
            [PermissionModules.Products] = new[] { "Allowed", "ViewOnly", "Denied" }, // ViewOnly = بيع بس من غير تعديل المنتجات
            [PermissionModules.Refunds] = new[] { "Allowed", "Denied" },
            [PermissionModules.Offers] = new[] { "Allowed", "ViewOnly", "Denied" },
            [PermissionModules.FollowUps] = new[] { "Allowed", "Denied" },
            [PermissionModules.Machines] = new[] { "Allowed", "Denied" },
            [PermissionModules.Salaries] = new[] { "Allowed", "Denied" },
            [PermissionModules.AuditLog] = new[] { "Allowed", "Denied" },
            [PermissionModules.Leads] = new[] { "Allowed", "Denied" },
        };

        /// <summary>
        /// لو الموديول الجديد ما اتحفظلوش قيمة لنوع الموظف لسه، بياخد قيمته من الموديول اللي كان بيغطيه قبل كده
        /// (عشان الموظفين الحاليين ما يتقفلش عليهم حاجة كانوا بيستخدموها).
        /// </summary>
        public static readonly Dictionary<string, string> InheritsFrom = new()
        {
            [PermissionModules.Shifts] = PermissionModules.Payments,
            [PermissionModules.Products] = PermissionModules.Payments,
            [PermissionModules.Refunds] = PermissionModules.Payments,
            [PermissionModules.Offers] = PermissionModules.Plans,
            [PermissionModules.FollowUps] = PermissionModules.Trainees,
            [PermissionModules.Machines] = PermissionModules.StaffPermissions,
            [PermissionModules.Salaries] = PermissionModules.StaffPermissions,
            [PermissionModules.AuditLog] = PermissionModules.StaffPermissions,
            [PermissionModules.Leads] = PermissionModules.NewTrainee,
        };

        /// <summary>القيمة الفعلية لكل الموديولات لنوع موظف (من الصفوف المحفوظة + الافتراضي + الوراثة)</summary>
        public static Dictionary<string, string> Effective(IReadOnlyDictionary<string, string> saved)
        {
            var result = new Dictionary<string, string>();
            foreach (var key in AllowedValues.Keys)
            {
                if (saved.TryGetValue(key, out var v) && AllowedValues[key].Contains(v))
                {
                    result[key] = v;
                    continue;
                }
                if (InheritsFrom.TryGetValue(key, out var parent))
                {
                    var pv = saved.TryGetValue(parent, out var p) ? p : "Denied";
                    // ViewRenew/OwnOnly/ViewOnly في الأب → نقرّبها لأقرب قيمة مسموحة في الابن
                    result[key] = pv == "Denied" ? "Denied"
                        : AllowedValues[key].Contains(pv) ? pv
                        : pv == "Allowed" ? "Allowed"
                        : AllowedValues[key].Contains("ViewOnly") ? "ViewOnly" : "Allowed";
                    continue;
                }
                result[key] = key == PermissionModules.Dashboard ? "Allowed" : "Denied";
            }
            return result;
        }
    }
}
