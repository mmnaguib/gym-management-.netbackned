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
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using System.IO.Compression;
var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.local.json",
    optional: true, reloadOnChange: true);
// ما نعلنش نوع السيرفر، وحد أقصى لحجم أي طلب (الصور/الإكسيل)
builder.WebHost.ConfigureKestrel(o =>
{
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = 10 * 1024 * 1024;
});
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
    o.MultipartBodyLengthLimit = 10 * 1024 * 1024);

builder.Services.Configure<WhatsAppOptions>(
    builder.Configuration.GetSection("WhatsApp"));

builder.Services.AddHttpClient<IWhatsAppService, WhatsAppService>(c => c.Timeout = TimeSpan.FromSeconds(15));
// جيم واحد: DefaultConnection. أكتر من جيم: قسم "Tenants" (شوف Services/Tenancy.cs و MULTI-GYM.md)
if (!builder.Configuration.GetSection("Tenants").GetChildren().Any()
    && string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("DefaultConnection")))
    throw new InvalidOperationException("DefaultConnection is missing.");

var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException(
        "JWT signing key is missing.");

var jwtIssuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException(
        "JWT issuer is missing.");

var jwtAudience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException(
        "JWT audience is missing.");

// مفتاح قصير = سهل يتكسر بالتخمين
if (Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("Jwt:Key must be at least 32 characters.");

// ===== أكتر من جيم: كل طلب بيكلم داتابيز الجيم بتاعه =====
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ITenantStore, ConfigTenantStore>();
builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddSingleton<TenantDatabaseInitializer>();

builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    var tenant = sp.GetRequiredService<ITenantContext>().Current
                 ?? sp.GetRequiredService<ITenantStore>().Default;
    options.UseSqlServer(tenant.ConnectionString)
        // فرق بسيط بين الموديل والـ snapshot ما يوقفش تطبيق الـ migrations (بيتكتب تحذير بس)
        .ConfigureWarnings(w => w.Log(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
});

// ===== ضغط الردود (الـ JSON بيقل 70-85%) — أسرع بين السيرفر و Vercel =====
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<BrotliCompressionProvider>();
    o.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

// ===== الحد من الطلبات (ضد تخمين الباسورد والسبام) =====
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await ctx.HttpContext.Response.WriteAsJsonAsync(
            new { message = "طلبات كثيرة — استنى دقيقة وحاول تاني" }, ct);
    };

    // تسجيل الدخول: 10 محاولات في الدقيقة لكل IP (وفوقها قفل الحساب بعد 5 غلط من Identity)
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
        "login:" + ClientIp.Get(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    // فورم الصفحة العامة: 5 في الساعة لكل IP
    o.AddPolicy("public-lead", http => RateLimitPartition.GetFixedWindowLimiter(
        "lead:" + ClientIp.Get(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));

    // حد عام واسع لأي طلب (يمنع إغراق السيرفر) — 600 طلب في الدقيقة لكل IP
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        RateLimitPartition.GetFixedWindowLimiter(
            "all:" + ClientIp.Get(http),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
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
            },

            // كل طلب: التوكن ده بتاع نفس الجيم؟ والحساب لسه نشط والباسورد ما اتغيرتش؟
            OnTokenValidated = async ctx =>
            {
                var principal = ctx.Principal!;
                var tenant = ctx.HttpContext.RequestServices.GetRequiredService<ITenantContext>().Current;
                if (tenant == null) return; // مش طلب /api (مفيش endpoints محمية بره /api)
                var tid = principal.FindFirst("tid")?.Value;
                if (tid != null && !string.Equals(tid, tenant.Key, StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Fail("Token belongs to another gym.");
                    return;
                }

                var userId = principal.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)?.Value;
                if (string.IsNullOrEmpty(userId)) { ctx.Fail("No subject."); return; }

                if (!await SessionValidator.IsValidAsync(ctx.HttpContext, userId, principal.FindFirst("sst")?.Value))
                    ctx.Fail("Session revoked.");
            }
        };
    });


builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
// سجل العمليات: أي عملية بتغيّر داتا ونجحت بتتسجل تلقائي
builder.Services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add<AuditActionFilter>());
// قفل الورديات تلقائي حسب الإعدادات
builder.Services.AddHostedService<ShiftAutoCloseService>();

builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    //app.UseSwagger();
    //app.UseSwaggerUI();
}

// هيدرز أمان على كل رد
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    if (ctx.Request.Path.StartsWithSegments("/api"))
        h["Cache-Control"] = "no-store"; // بيانات العملاء والفلوس ما تتخزنش في أي cache
    await next();
});

if (!app.Environment.IsDevelopment())
    app.UseHsts();

app.UseResponseCompression();
app.UseHttpsRedirection();

// الصور المرفوعة: قبل الـ auth (مش محتاجاه) ومتخزنة في المتصفح 7 أيام (أسماءها فريدة)
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        c.Context.Response.Headers["Cache-Control"] = "public,max-age=604800";
        c.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    }
});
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
// تحديد الجيم + تجهيز داتابيزه (لازم قبل الـ authentication عشان التوكن يتراجع على الجيم الصح)
app.UseMiddleware<TenantMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
// الصفحة الرئيسية للـ API: بدل 404 لما حد يفتح الرابط من غير /api
app.MapGet("/", () => Results.Ok(new { name = "Gym API", status = "running", time = DateTime.UtcNow }));
// للـ ping (UptimeRobot / cron-job.org كل 5 دقايق) عشان السيرفر ما ينامش
app.MapGet("/health", (ITenantStore store, TenantDatabaseInitializer init) => Results.Ok(new
{
    status = "ok",
    ready = store.All().All(t => init.IsReady(t.Key)),
    time = DateTime.UtcNow
}));
// تجهيز داتابيز كل جيم (migrations + seed) في الخلفية — السيرفر بيبدأ يستقبل طلبات فورًا،
// وأي طلب لجيم لسه بيتجهز بيستنى نفس المهمة (مش بيعيدها). لو فشلت، بتتعاد مع الطلب الجاي،
// والتفاصيل بتتكتب في logs/stdout (وتظهر في الرد لو Diagnostics:ShowStartupErrors=true).
app.Lifetime.ApplicationStarted.Register(() =>
{
    var store = app.Services.GetRequiredService<ITenantStore>();
    var init = app.Services.GetRequiredService<TenantDatabaseInitializer>();
    foreach (var tenant in store.All().Where(t => t.IsActive))
    {
        _ = Task.Run(async () =>
        {
            try { await init.EnsureAsync(tenant); }
            catch (Exception ex) { Console.Error.WriteLine($"STARTUP ERROR (gym '{tenant.Key}'): {ex}"); }
        });
    }
});

app.Run();
