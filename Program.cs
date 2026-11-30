using gym.Data;
using gym.Data.Models;
using gym.Eums;
using gym.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.local.json",
    optional: true, reloadOnChange: true);
builder.Services.Configure<WhatsAppOptions>(
    builder.Configuration.GetSection("WhatsApp"));

builder.Services.AddHttpClient<IWhatsAppService, WhatsAppService>(c => c.Timeout = TimeSpan.FromSeconds(15));
var connectionString =
    builder.Configuration.GetConnectionString(
        "DefaultConnection")
    ?? throw new InvalidOperationException(
        "DefaultConnection is missing.");

var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException(
        "JWT signing key is missing.");

var jwtIssuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException(
        "JWT issuer is missing.");

var jwtAudience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException(
        "JWT audience is missing.");

builder.Services.AddDbContext<AppDbContext>(
    options => options.UseSqlServer(connectionString)
        // فرق بسيط بين الموديل والـ snapshot ما يوقفش تطبيق الـ migrations (بيتكتب تحذير بس)
        .ConfigureWarnings(w => w.Log(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddCors();
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;

        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireNonAlphanumeric = false;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan =
            TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme =
            JwtBearerDefaults.AuthenticationScheme;

        options.DefaultChallengeScheme =
            JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters =
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwtIssuer,

                ValidateAudience = true,
                ValidAudience = jwtAudience,

                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes(jwtKey)),

                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),

                NameClaimType = "name",
                RoleClaimType = "role"
            };

        // التوكن بيتقري من الكوكي HttpOnly (gym_auth) لو مفيش Authorization header.
        // لازم الطلب يكون جاي من الواجهة (هيدر X-Requested-With) — حماية إضافية ضد CSRF.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                if (string.IsNullOrEmpty(ctx.Token)
                    && !ctx.Request.Headers.ContainsKey("Authorization")
                    && ctx.Request.Cookies.TryGetValue(gym.Controllers.AuthController.CookieName, out var cookie)
                    && !string.IsNullOrEmpty(cookie)
                    && ctx.Request.Headers["X-Requested-With"] == "gym-web")
                {
                    ctx.Token = cookie;
                }
                return Task.CompletedTask;
            }
        };
    });


builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
// سجل العمليات: أي عملية بتغيّر داتا ونجحت بتتسجل تلقائي
builder.Services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add<AuditActionFilter>());
// قفل الورديات تلقائي حسب الإعدادات
builder.Services.AddHostedService<ShiftAutoCloseService>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    //app.UseSwagger();
    //app.UseSwaggerUI();
}

app.UseHttpsRedirection();
// CORS: لو Cors:AllowedOrigins فيها عناوين (زي https://your-app.vercel.app) يبقى مسموح لها بس،
// ولو فاضية يبقى مفتوح لأي موقع (الـ API بيعتمد على JWT في الهيدر مش كوكيز)
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?.Where(o => !string.IsNullOrWhiteSpace(o)).Select(o => o.TrimEnd('/')).ToArray()
    ?? Array.Empty<string>();
app.UseCors(c =>
{
    // الواجهة بتكلم الـ API من نفس الدومين (proxy) فالكوكي مش محتاج CORS.
    // لو الواجهة بتكلم الـ API مباشرة من دومين تاني: حط الدومين في Cors:AllowedOrigins
    // (لازم دومينات محددة عشان الكوكي يتبعت — AllowCredentials مينفعش مع أي دومين)
    if (allowedOrigins.Length > 0) c.WithOrigins(allowedOrigins).AllowCredentials();
    else c.AllowAnyOrigin();
    c.AllowAnyHeader().AllowAnyMethod()
     .WithExposedHeaders("Content-Disposition"); // اسم ملف الإكسيل في التصدير
});
app.UseAuthentication();
app.UseAuthorization();
app.UseStaticFiles();
app.MapControllers();
// الصفحة الرئيسية للـ API: بدل 404 لما حد يفتح الرابط من غير /api
app.MapGet("/", () => Results.Ok(new { name = "Gym API", status = "running", time = DateTime.UtcNow }));
// لو حصل خطأ وقت التشغيل (داتابيز/سيد) السيرفر ما يقعش بـ 500.30.
// التفاصيل بتتكتب في logs/stdout دايمًا، وبتظهر في المتصفح بس في Development
// أو لو Diagnostics:ShowStartupErrors=true (للتشخيص المؤقت).
Exception? startupError = null;
try
{
using (var scope = app.Services.CreateScope())
{
    var sp = scope.ServiceProvider;

    // إنشاء/تحديث جداول الداتابيز تلقائي (بيطبّق أي migration لسه ما اتطبقتش)
    // آمن لو الجداول موجودة: EF بيشوف __EFMigrationsHistory ويطبّق الناقص بس.
    // تقدر توقفه بـ Database__AutoMigrate=false لو حبيت تطبّق الـ SQL بإيدك.
    if (app.Configuration.GetValue("Database:AutoMigrate", true))
    {
        var db = sp.GetRequiredService<AppDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(3));
        try
        {
            await db.Database.MigrateAsync();
        }
        catch (Exception migrateEx)
        {
            // ما نقعش هنا — SchemaGuard تحت بيكمّل الجداول/الأعمدة الناقصة
            Console.Error.WriteLine("MIGRATE WARNING: " + migrateEx.Message);
        }
    }

    // ضمان إن جداول وأعمدة آخر تحديثات موجودة (حتى لو Migrate ما طبقهاش لأي سبب)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaGuard");
        await SchemaGuard.EnsureAsync(db, logger);
    }

    await DbSeeder.SeedRolesAsync(sp.GetRequiredService<RoleManager<IdentityRole>>());
    await DbSeeder.MigratePermissionKeysAsync(sp.GetRequiredService<AppDbContext>());
    // توحيد التوقيت: تحويل التواريخ القديمة اللي اتسجلت UTC (مرة واحدة)
    await DbSeeder.ConvertUtcTimestampsToLocalAsync(sp.GetRequiredService<AppDbContext>());
    // توحيد اسم الموظف في السجلات القديمة (مرة واحدة)
    await DbSeeder.UnifyStaffNamesAsync(sp.GetRequiredService<AppDbContext>());
    await DbSeeder.SeedAdminAsync(
        sp.GetRequiredService<UserManager<ApplicationUser>>(),
        sp.GetRequiredService<AppDbContext>(),
        sp.GetRequiredService<IConfiguration>());
}
}
catch (Exception ex)
{
    startupError = ex;
    Console.Error.WriteLine("STARTUP ERROR: " + ex);
}

if (startupError != null)
{
    var showDetails = app.Environment.IsDevelopment()
        || app.Configuration.GetValue("Diagnostics:ShowStartupErrors", false);
    app.Run(async ctx =>
    {
        ctx.Response.StatusCode = 500;
        ctx.Response.ContentType = "text/plain; charset=utf-8";
        await ctx.Response.WriteAsync(showDetails
            ? "STARTUP ERROR:\n\n" + startupError
            : "Server startup failed. Check logs/stdout on the server.");
    });
}

app.Run();
