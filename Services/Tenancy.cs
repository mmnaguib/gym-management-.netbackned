using System.Collections.Concurrent;
using gym.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace gym.Services
{
    // =====================================================================
    // تشغيل أكتر من جيم على نفس السيرفر (Multi-gym / Multi-tenant)
    //
    // الفكرة: كل جيم ليه داتابيز منفصلة تمامًا (عملاءه وفلوسه وموظفينه محدش يشوفهم)،
    // والكود والسيرفر واحد. الجيم بيتحدد من:
    //   1) هيدر X-Gym اللي الواجهة بتبعته (REACT_APP_GYM في Vercel/Netlify)
    //   2) أو اسم الدومين (Hosts في الإعدادات)
    //
    // لو مفيش قسم "Tenants" في appsettings → السيستم بيشتغل زي الأول بالظبط (جيم واحد
    // على DefaultConnection) — يعني مفيش أي حاجة بتتكسر للعميل الحالي.
    //
    // إضافة جيم جديد = داتابيز فاضية + سطر في appsettings.Production.json + Restart.
    // أول طلب هيعمل الجداول والأدمن تلقائي.
    // =====================================================================

    public class TenantInfo
    {
        public string Key { get; set; } = "default";
        public string Name { get; set; } = "";
        public string ConnectionString { get; set; } = "";
        /// <summary>دومينات الجيم (اختياري) زي gym1.vercel.app أو app.gym1.com</summary>
        public string[] Hosts { get; set; } = Array.Empty<string>();
        /// <summary>إيقاف الجيم يدويًا (مثلًا لو مدفعش)</summary>
        public bool IsActive { get; set; } = true;
        /// <summary>آخر يوم في اشتراك الجيم في السيستم (اختياري). بعده السيستم بيقفل لحد ما يتجدد.</summary>
        public DateOnly? ExpiresAt { get; set; }

        /// <summary>بيانات أول أدمن للجيم ده (لو فاضية بتتاخد من SeedAdmin)</summary>
        public string? AdminUserName { get; set; }
        public string? AdminEmail { get; set; }
        public string? AdminPassword { get; set; }

        public bool IsExpired => ExpiresAt.HasValue && ExpiresAt.Value < AppClock.TodayDate;
    }

    public interface ITenantStore
    {
        bool IsMultiTenant { get; }
        IReadOnlyList<TenantInfo> All();
        TenantInfo? Find(string? key);
        TenantInfo? FindByHost(string? host);
        TenantInfo Default { get; }
    }

    /// <summary>بيقرا الجيمات من قسم "Tenants" في الإعدادات (بيتحدث لوحده لو الملف اتعدل)</summary>
    public class ConfigTenantStore : ITenantStore
    {
        private readonly IConfiguration _config;
        private volatile IReadOnlyList<TenantInfo>? _cache;
        private volatile bool _multi;

        public ConfigTenantStore(IConfiguration config)
        {
            _config = config;
            // لو appsettings اتعدل (جيم جديد/تجديد اشتراك) القائمة بتتحدث من غير Restart
            Microsoft.Extensions.Primitives.ChangeToken.OnChange(config.GetReloadToken, () => _cache = null);
        }

        public bool IsMultiTenant
        {
            get { _ = All(); return _multi; }
        }

        public IReadOnlyList<TenantInfo> All()
        {
            var cached = _cache;
            if (cached != null) return cached;

            var list = new List<TenantInfo>();
            foreach (var section in _config.GetSection("Tenants").GetChildren())
            {
                var t = section.Get<TenantInfo>() ?? new TenantInfo();
                t.Key = section.Key.Trim().ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(t.ConnectionString)) continue;
                list.Add(t);
            }
            _multi = list.Count > 0;
            if (list.Count == 0) list.Add(Default);
            _cache = list;
            return list;
        }

        public TenantInfo Default => new()
        {
            Key = "default",
            Name = "default",
            ConnectionString = _config.GetConnectionString("DefaultConnection") ?? ""
        };

        public TenantInfo? Find(string? key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            key = key.Trim().ToLowerInvariant();
            return All().FirstOrDefault(t => t.Key == key);
        }

        public TenantInfo? FindByHost(string? host)
        {
            if (string.IsNullOrWhiteSpace(host)) return null;
            host = host.Split(',')[0].Trim().Split(':')[0].ToLowerInvariant();
            return All().FirstOrDefault(t =>
                t.Hosts.Any(h => string.Equals(h.Trim(), host, StringComparison.OrdinalIgnoreCase)));
        }
    }

    /// <summary>الجيم بتاع الطلب الحالي (Scoped)</summary>
    public interface ITenantContext
    {
        TenantInfo? Current { get; set; }
    }

    public class TenantContext : ITenantContext
    {
        public TenantInfo? Current { get; set; }
    }

    /// <summary>
    /// تجهيز داتابيز كل جيم (migrations + seed) مرة واحدة بس لكل تشغيل للسيرفر.
    /// بيبدأ في الخلفية أول ما السيرفر يقوم، وأي طلب بيستنى نفس المهمة لو لسه ما خلصتش.
    /// </summary>
    public class TenantDatabaseInitializer
    {
        private readonly ConcurrentDictionary<string, Lazy<Task>> _runs = new();
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<TenantDatabaseInitializer> _logger;

        public TenantDatabaseInitializer(IServiceScopeFactory scopeFactory, ILogger<TenantDatabaseInitializer> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        public bool IsReady(string key) =>
            _runs.TryGetValue(key, out var run) && run.IsValueCreated && run.Value.IsCompletedSuccessfully;

        public async Task EnsureAsync(TenantInfo tenant)
        {
            var run = _runs.GetOrAdd(tenant.Key,
                _ => new Lazy<Task>(() => RunAsync(tenant), LazyThreadSafetyMode.ExecutionAndPublication));
            try
            {
                await run.Value;
            }
            catch
            {
                // فشل (الداتابيز وقعت مثلًا) → نسمح بمحاولة تانية مع الطلب الجاي
                _runs.TryRemove(new KeyValuePair<string, Lazy<Task>>(tenant.Key, run));
                throw;
            }
        }

        private async Task RunAsync(TenantInfo tenant)
        {
            var started = DateTime.UtcNow;
            using var scope = _scopeFactory.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().Current = tenant;
            await DatabaseStartup.InitializeAsync(scope.ServiceProvider, tenant);
            _logger.LogWarning("Database ready for gym '{Gym}' in {Ms} ms",
                tenant.Key, (int)(DateTime.UtcNow - started).TotalMilliseconds);
        }
    }

    /// <summary>
    /// بيحدد الجيم لكل طلب /api وبيتأكد إن داتابيزه جاهزة وإن اشتراكه شغال.
    /// </summary>
    public class TenantMiddleware
    {
        public const string HeaderName = "X-Gym";
        private readonly RequestDelegate _next;

        public TenantMiddleware(RequestDelegate next) => _next = next;

        public async Task InvokeAsync(HttpContext ctx, ITenantStore store, ITenantContext tenantContext,
            TenantDatabaseInitializer initializer, IConfiguration config, IWebHostEnvironment env)
        {
            if (!ctx.Request.Path.StartsWithSegments("/api"))
            {
                await _next(ctx);
                return;
            }

            TenantInfo? tenant;
            if (store.IsMultiTenant)
            {
                tenant = store.Find(ctx.Request.Headers[HeaderName])
                      ?? store.FindByHost(ctx.Request.Headers["X-Forwarded-Host"])
                      ?? store.FindByHost(ctx.Request.Host.Host);
                if (tenant == null)
                {
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    await ctx.Response.WriteAsJsonAsync(new { message = "الجيم غير معروف", code = "UNKNOWN_GYM" });
                    return;
                }
            }
            else
            {
                tenant = store.Default;
            }

            if (!tenant.IsActive || tenant.IsExpired)
            {
                ctx.Response.StatusCode = StatusCodes.Status402PaymentRequired;
                await ctx.Response.WriteAsJsonAsync(new
                {
                    message = "اشتراك الجيم في السيستم متوقف — برجاء التواصل مع الدعم الفني للتجديد",
                    code = "GYM_SUSPENDED"
                });
                return;
            }

            tenantContext.Current = tenant;

            try
            {
                await initializer.EnsureAsync(tenant);
            }
            catch (Exception ex)
            {
                var showDetails = env.IsDevelopment() || config.GetValue("Diagnostics:ShowStartupErrors", false);
                ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await ctx.Response.WriteAsJsonAsync(new
                {
                    message = "السيرفر بيجهز — حاول تاني بعد لحظات",
                    code = "STARTING",
                    details = showDetails ? ex.ToString() : null
                });
                return;
            }

            await _next(ctx);
        }
    }

    /// <summary>
    /// فحص سريع لكل طلب مسجل دخول: الحساب لسه نشط؟ كلمة السر ما اتغيرتش؟
    /// (لو الأدمن وقف موظف أو غيّر الباسورد → التوكن القديم يتلغي فورًا بدل ما يفضل شغال 8 ساعات)
    /// النتيجة بتتخزن دقيقة واحدة في الذاكرة عشان ما نضربش الداتابيز مع كل طلب.
    /// </summary>
    public static class SessionValidator
    {
        public static string CacheKey(string tenant, string userId) => $"sess:{tenant}:{userId}";

        public static async Task<bool> IsValidAsync(HttpContext http, string userId, string? stampClaim)
        {
            var tenant = http.RequestServices.GetRequiredService<ITenantContext>().Current?.Key ?? "default";
            var cache = http.RequestServices.GetRequiredService<IMemoryCache>();
            var key = CacheKey(tenant, userId);

            if (!cache.TryGetValue(key, out (bool Active, string? Stamp) info))
            {
                var db = http.RequestServices.GetRequiredService<AppDbContext>();
                var user = await db.Users.AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new { u.IsActive, u.SecurityStamp })
                    .FirstOrDefaultAsync();
                info = (user?.IsActive ?? false, user?.SecurityStamp);
                cache.Set(key, info, TimeSpan.FromSeconds(60));
            }

            if (!info.Active) return false;
            // توكنات قديمة (قبل التحديث) ملهاش stamp → بنقبلها لحد ما تنتهي
            return stampClaim == null || stampClaim == info.Stamp;
        }

        /// <summary>بعد تغيير الباسورد/الإيقاف: امسح الكاش عشان التغيير يسري فورًا</summary>
        public static void Invalidate(HttpContext http, string userId)
        {
            var tenant = http.RequestServices.GetRequiredService<ITenantContext>().Current?.Key ?? "default";
            http.RequestServices.GetRequiredService<IMemoryCache>().Remove(CacheKey(tenant, userId));
        }
    }

    /// <summary>عنوان الـ IP الحقيقي للعميل (ورا Vercel/Netlify/IIS) — للحد من الطلبات بس</summary>
    public static class ClientIp
    {
        public static string Get(HttpContext ctx)
        {
            var fwd = ctx.Request.Headers["X-Forwarded-For"].ToString();
            if (!string.IsNullOrWhiteSpace(fwd))
            {
                var first = fwd.Split(',')[0].Trim();
                if (first.Length is > 0 and <= 64) return first;
            }
            return ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        }
    }

    /// <summary>
    /// مكان رفع الصور: wwwroot/uploads/{sub} — ولو أكتر من جيم: wwwroot/uploads/{gym}/{sub}
    /// عشان صور كل جيم تبقى منفصلة.
    /// </summary>
    public static class UploadPaths
    {
        public static (string Folder, string UrlPrefix) For(HttpContext ctx, string? sub = null)
        {
            var store = ctx.RequestServices.GetRequiredService<ITenantStore>();
            var tenant = ctx.RequestServices.GetRequiredService<ITenantContext>().Current;
            var parts = new List<string> { "uploads" };
            if (store.IsMultiTenant && tenant != null) parts.Add(tenant.Key);
            if (!string.IsNullOrWhiteSpace(sub)) parts.Add(sub);

            var folder = Path.Combine(new[] { Directory.GetCurrentDirectory(), "wwwroot" }.Concat(parts).ToArray());
            Directory.CreateDirectory(folder);
            return (folder, "/" + string.Join('/', parts));
        }
    }

    /// <summary>التأكد إن الملف المرفوع صورة فعلًا (من أول بايتات الملف، مش من الامتداد بس)</summary>
    public static class ImageValidator
    {
        public static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".webp" };

        public static async Task<bool> IsImageAsync(IFormFile file)
        {
            var header = new byte[12];
            await using var s = file.OpenReadStream();
            var read = await s.ReadAsync(header.AsMemory(0, header.Length));
            if (read < 4) return false;

            // JPEG: FF D8 FF
            if (header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF) return true;
            // PNG: 89 50 4E 47
            if (header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47) return true;
            // WEBP: "RIFF"...."WEBP"
            if (read >= 12 && header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F'
                && header[8] == 'W' && header[9] == 'E' && header[10] == 'B' && header[11] == 'P') return true;
            return false;
        }
    }
}
