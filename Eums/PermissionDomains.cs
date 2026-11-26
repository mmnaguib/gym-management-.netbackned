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
        };
    }
}
