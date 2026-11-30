namespace gym.Data
{
    /// <summary>
    /// حساب الأدمن اللي بيتعمل تلقائي (SeedAdmin) محتاج StaffProfile عشان يدخل بصلاحيات المدير،
    /// بس مش موظف حقيقي — فمش بيظهر في قايمة الموظفين ولا المرتبات ولا عدد الموظفين.
    /// </summary>
    public static class StaffQueries
    {
        private const string SeedFirstName = "system";
        private const string SeedLastName = "administrator";

        public static IQueryable<StaffProfile> ExcludeSeedAdmin(this IQueryable<StaffProfile> query, IConfiguration config)
        {
            var seedUserName = config["SeedAdmin:UserName"];
            var hasSeedUser = !string.IsNullOrWhiteSpace(seedUserName);

            return query.Where(s =>
                !(s.FirstName == SeedFirstName && s.LastName == SeedLastName) &&
                (!hasSeedUser || s.User.UserName != seedUserName));
        }

        public static bool IsSeedAdmin(StaffProfile staff, string? userName, IConfiguration config)
        {
            var seedUserName = config["SeedAdmin:UserName"];
            return (staff.FirstName == SeedFirstName && staff.LastName == SeedLastName) ||
                   (!string.IsNullOrWhiteSpace(seedUserName) && userName == seedUserName);
        }
    }
}
