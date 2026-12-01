using gym.Data;

namespace gym.Services
{
    /// <summary>
    /// بيلف كل 5 دقايق ويقفل أي وردية عدّت وقت القفل التلقائي (حسب إعدادات الورديات).
    /// فيه كمان فحص تاني وقت أي عملية فلوس، فلو السيرفر كان واقف الوردية برضه هتتقفل صح.
    /// </summary>
    public class ShiftAutoCloseService : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<ShiftAutoCloseService> _logger;
        private readonly TenantDatabaseInitializer _initializer;
        private readonly ITenantStore _store;

        public ShiftAutoCloseService(IServiceScopeFactory scopeFactory, ILogger<ShiftAutoCloseService> logger,
            TenantDatabaseInitializer initializer, ITenantStore store)
        {
            _store = store;
            _scopeFactory = scopeFactory;
            _logger = logger;
            _initializer = initializer;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // استنى شوية لحد ما التطبيق يخلص الـ seeding
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

            using var timer = new PeriodicTimer(Interval);
            do
            {
                // كل جيم لوحده (لو جيم واحد وقع، الباقي يكمل عادي)
                var tenants = _store.All().Where(t => t.IsActive && !t.IsExpired).ToList();
                foreach (var tenant in tenants)
                {
                    try
                    {
                        await _initializer.EnsureAsync(tenant);
                        using var scope = _scopeFactory.CreateScope();
                        scope.ServiceProvider.GetRequiredService<ITenantContext>().Current = tenant;
                        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                        var closed = await ShiftQueries.AutoCloseOverdueAsync(ctx);
                        if (closed > 0)
                            _logger.LogInformation("Gym {Gym}: auto-closed {Count} cash shift(s)", tenant.Key, closed);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // ما نوقفش الخدمة بسبب خطأ مؤقت (الداتابيز مثلًا)
                        _logger.LogError(ex, "Shift auto-close failed for gym {Gym}", tenant.Key);
                    }
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }
}
