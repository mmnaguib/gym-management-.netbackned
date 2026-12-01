using gym.Data.Models;
using gym.Eums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace gym.Data;

public static class DbSeeder
{
    /// <summary>
    /// تصحيح لمرة واحدة: أعمدة كانت بتتسجل بـ UTC (DateTime.UtcNow) قبل توحيد التوقيت.
    /// بنحوّلها لتوقيت مصر (مع الصيفي) عشان تتطابق مع باقي الداتا والتقارير.
    /// بيتعلّم في جدول الإعدادات إنه اتنفذ، فمش بيتكرر.
    /// </summary>
    public static async Task ConvertUtcTimestampsToLocalAsync(AppDbContext context)
    {
        const string flagKey = "TimestampsConvertedToLocal";
        if (await context.Settings.AnyAsync(s => s.Key == flagKey)) return;

        // (الجدول، العمود) اللي كانت بتتكتب بـ DateTime.UtcNow
        var columns = new (string Table, string Column)[]
        {
            ("Payments", "Date"),
            ("Attendance", "CheckInTime"),
            ("AuditLogs", "Time"),
            ("Trainees", "CreatedAt"),
            ("Staffs", "CreatedAt"),
            ("PaymentRequests", "CreatedAt"),
            ("Expenses", "CreatedAt"),
            ("TraineeIntakes", "CompletedAt"),
        };

        await using var tx = await context.Database.BeginTransactionAsync();
        foreach (var (table, column) in columns)
        {
            // أسماء ثابتة من الكود (مش من المستخدم) — فمفيش SQL injection
            // COL_LENGTH بيتأكد إن العمود موجود قبل التعديل
            var sql = $@"
IF COL_LENGTH('{table}', '{column}') IS NOT NULL
    UPDATE [{table}]
    SET [{column}] = CONVERT(datetime2, ([{column}] AT TIME ZONE 'UTC') AT TIME ZONE '{AppClock.SqlTimeZone}')
    WHERE [{column}] IS NOT NULL;";
#pragma warning disable EF1002 // أسماء جداول ثابتة
            await context.Database.ExecuteSqlRawAsync(sql);
#pragma warning restore EF1002
        }

        context.Settings.Add(new Setting { Key = flagKey, Value = AppClock.Now.ToString("O") });
        await context.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>
    /// تصحيح لمرة واحدة: بعض الشاشات كانت بتسجل اسم المستخدم (رقم التليفون) مكان اسم الموظف.
    /// بنستبدله بالاسم الكامل في كل الجداول اللي فيها اسم موظف عشان السجلات والتقارير تبقى موحدة.
    /// </summary>
    public static async Task UnifyStaffNamesAsync(AppDbContext context)
    {
        const string flagKey = "StaffNamesUnified";
        if (await context.Settings.AnyAsync(s => s.Key == flagKey)) return;

        var staff = await context.Staffs.AsNoTracking()
            .Where(s => s.User.UserName != null)
            .Select(s => new { UserName = s.User.UserName!, s.FirstName, s.LastName })
            .ToListAsync();

        // (الجدول، العمود) — أسماء ثابتة من الكود
        var columns = new (string Table, string Column)[]
        {
            ("Payments", "StaffName"), ("ProductSales", "StaffName"), ("Refunds", "StaffName"),
            ("CashShifts", "StaffName"), ("CashShifts", "ClosedByName"), ("CashMovements", "StaffName"),
            ("Expenses", "StaffName"), ("AuditLogs", "StaffName"), ("SubscriptionFreezes", "StaffName"),
            ("SubscriptionFreezes", "EndedEarlyBy"), ("MemberFollowUps", "StaffName"),
            ("PlanOffers", "StaffName"), ("SubscriptionPlanChanges", "StaffName"),
            ("Attendance", "RecordedByUserId"),
        };

        await using var tx = await context.Database.BeginTransactionAsync();
        foreach (var s in staff)
        {
            var fullName = $"{s.FirstName} {s.LastName}".Trim();
            if (fullName.Length == 0 || fullName == s.UserName) continue;
            foreach (var (table, column) in columns)
            {
#pragma warning disable EF1002 // أسماء جداول ثابتة، والقيم parameters
                await context.Database.ExecuteSqlRawAsync(
                    $"IF COL_LENGTH('{table}', '{column}') IS NOT NULL UPDATE [{table}] SET [{column}] = {{0}} WHERE [{column}] = {{1}};",
                    fullName, s.UserName);
#pragma warning restore EF1002
            }
        }
        context.Settings.Add(new Setting { Key = flagKey, Value = AppClock.Now.ToString("O") });
        await context.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public static async Task SeedRolesAsync(RoleManager<IdentityRole> roleManager)
    {
        string[] roles = { AppRoles.Staff, AppRoles.Trainee, AppRoles.Parent };

        foreach (var role in roles)
        {
            if (await roleManager.RoleExistsAsync(role)) continue;

            var result = await roleManager.CreateAsync(new IdentityRole(role));
            if (!result.Succeeded)
                throw new InvalidOperationException($"Could not create role: {role}");
        }
    }

    // الموديولات اتغيرت أسماؤها (Members -> Trainees و NewMember -> NewTrainee)
    // الصفوف القديمة في StaffTypePermissions بتتنقل للاسم الجديد عشان الصلاحيات المتسجلة متضيعش
    private static readonly Dictionary<string, string> RenamedPermissionKeys = new()
    {
        ["Members"] = PermissionModules.Trainees,
        ["NewMember"] = PermissionModules.NewTrainee,
    };

    public static async Task MigratePermissionKeysAsync(AppDbContext context)
    {
        var oldKeys = RenamedPermissionKeys.Keys.ToList();
        var oldRows = await context.StaffTypePermissions
            .Where(p => oldKeys.Contains(p.PermissionKey))
            .ToListAsync();
        if (oldRows.Count == 0) return;

        foreach (var row in oldRows)
        {
            var newKey = RenamedPermissionKeys[row.PermissionKey];
            var exists = await context.StaffTypePermissions
                .AnyAsync(p => p.StaffType == row.StaffType && p.PermissionKey == newKey);

            if (exists)
                context.StaffTypePermissions.Remove(row); // اتحفظت بالاسم الجديد قبل كده
            else
                row.PermissionKey = newKey;
        }

        await context.SaveChangesAsync();
    }

    public static async Task SeedAdminAsync(
        UserManager<ApplicationUser> userManager,
        AppDbContext context,
        IConfiguration configuration,
        gym.Services.TenantInfo? tenant = null)
    {
        // كل جيم ممكن يبقى ليه بيانات أدمن خاصة بيه (Tenants:{gym}:AdminUserName ...)،
        // ولو مش موجودة بتتاخد من SeedAdmin العامة
        static string? Pick(string? a, string? b) => string.IsNullOrWhiteSpace(a) ? b : a;
        var userName = Pick(tenant?.AdminUserName, configuration["SeedAdmin:UserName"]);
        var email = Pick(tenant?.AdminEmail, configuration["SeedAdmin:Email"]);
        var password = Pick(tenant?.AdminPassword, configuration["SeedAdmin:Password"]);
        var fullName = configuration["SeedAdmin:FullName"] ?? "System Administrator";

        if (string.IsNullOrWhiteSpace(userName) ||
            string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(password))
        {
            // بيانات الأدمن الأول مش متضبطة، اضبطها قبل أول تشغيل
            return;
        }

        // 1) الحساب
        var admin = await userManager.FindByNameAsync(userName);
        if (admin == null)
        {
            admin = new ApplicationUser
            {
                UserName = userName,
                Email = email,
                EmailConfirmed = true,
                // الباسورد الأولى معروفة (من الإعدادات) → لازم تتغير أول دخول
                MustChangePassword = true
            };

            var createResult = await userManager.CreateAsync(admin, password);
            if (!createResult.Succeeded)
            {
                var errors = string.Join(Environment.NewLine,
                    createResult.Errors.Select(e => $"{e.Code}: {e.Description}"));
                throw new InvalidOperationException(
                    $"Failed to create admin:{Environment.NewLine}{errors}");
            }
        }
        else if (configuration.GetValue("SeedAdmin:ResetPassword", false))
        {
            // استرجاع حساب الأدمن: بيرجّع الباسورد للي في الإعدادات ويفك القفل ويفعّل الحساب.
            // شغّله مرة واحدة بـ SeedAdmin:ResetPassword=true وبعد ما تدخل رجّعه false.
            var resetToken = await userManager.GeneratePasswordResetTokenAsync(admin);
            var resetResult = await userManager.ResetPasswordAsync(admin, resetToken, password);
            if (!resetResult.Succeeded)
            {
                var errors = string.Join(Environment.NewLine,
                    resetResult.Errors.Select(e => $"{e.Code}: {e.Description}"));
                throw new InvalidOperationException(
                    $"Failed to reset admin password:{Environment.NewLine}{errors}");
            }

            admin.MustChangePassword = true;
            await userManager.SetLockoutEndDateAsync(admin, null);
            await userManager.ResetAccessFailedCountAsync(admin);
            admin.IsActive = true;
            await userManager.UpdateAsync(admin);
        }

        // 2) الدور
        if (!await userManager.IsInRoleAsync(admin, AppRoles.Staff))
        {
            var roleResult = await userManager.AddToRoleAsync(admin, AppRoles.Staff);
            if (!roleResult.Succeeded)
                throw new InvalidOperationException("Could not assign the Staff role.");
        }

        // 3) الـ Profile
        var hasProfile = await context.Staffs.AnyAsync(s => s.UserId == admin.Id);
        if (!hasProfile)
        {
            context.Staffs.Add(new StaffProfile
            {
                UserId = admin.Id,
                FirstName = "system",
                LastName = "administrator",
                Type = StaffType.Manager,
                IsActive = true
            });
            await context.SaveChangesAsync();
        }
    }
}