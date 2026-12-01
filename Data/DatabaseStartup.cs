using gym.Data.Models;
using gym.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace gym.Data
{
    /// <summary>
    /// تجهيز داتابيز جيم: migrations + SchemaGuard + الـ seed.
    /// كان بيتنفذ كله في Program.cs قبل ما السيرفر يقبل أي طلب (وده كان سبب بطء أول فتحة بعد الرفع/الخمول).
    /// دلوقتي بيتنفذ في الخلفية، ولو مفيش migrations جديدة بيخلص في كام query بس.
    /// </summary>
    public static class DatabaseStartup
    {
        public static async Task InitializeAsync(IServiceProvider sp, TenantInfo tenant)
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var db = sp.GetRequiredService<AppDbContext>();
            var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseStartup");

            // 1) الـ migrations — بنطبّق بس لو فيه حاجة ناقصة (query واحدة على __EFMigrationsHistory)
            if (config.GetValue("Database:AutoMigrate", true))
            {
                db.Database.SetCommandTimeout(TimeSpan.FromMinutes(3));
                try
                {
                    var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
                    if (pending.Count > 0)
                    {
                        logger.LogWarning("Gym '{Gym}': applying {Count} migration(s)", tenant.Key, pending.Count);
                        await db.Database.MigrateAsync();
                    }
                }
                catch (Exception migrateEx)
                {
                    // ما نقعش هنا — SchemaGuard تحت بيكمّل الجداول/الأعمدة الناقصة
                    logger.LogError(migrateEx, "MIGRATE WARNING for gym '{Gym}'", tenant.Key);
                }
                db.Database.SetCommandTimeout((int?)null);
            }

            // 2) ضمان الجداول/الأعمدة الأخيرة (بيتخطى أي خطوة متسجلة قبل كده)
            await SchemaGuard.EnsureAsync(db, logger);

            // الموظفين اللي اتوقفوا قبل التحديث ده: نقفل حساب الدخول بتاعهم كمان
            await db.Database.ExecuteSqlRawAsync(
                @"UPDATE u SET u.[IsActive] = 0
                  FROM [AspNetUsers] u INNER JOIN [Staffs] s ON s.[UserId] = u.[Id]
                  WHERE s.[IsActive] = 0 AND u.[IsActive] = 1;");

            // 3) الـ seed
            await DbSeeder.SeedRolesAsync(sp.GetRequiredService<RoleManager<IdentityRole>>());
            await DbSeeder.MigratePermissionKeysAsync(db);
            await DbSeeder.ConvertUtcTimestampsToLocalAsync(db);
            await DbSeeder.UnifyStaffNamesAsync(db);
            await DbSeeder.SeedAdminAsync(
                sp.GetRequiredService<UserManager<ApplicationUser>>(),
                db,
                config,
                tenant);
        }
    }
}
