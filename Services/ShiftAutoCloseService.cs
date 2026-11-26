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

        public ShiftAutoCloseService(IServiceScopeFactory scopeFactory, ILogger<ShiftAutoCloseService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // استنى شوية لحد ما التطبيق يخلص الـ seeding
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

            using var timer = new PeriodicTimer(Interval);
            do
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var closed = await ShiftQueries.AutoCloseOverdueAsync(ctx);
                    if (closed > 0)
                        _logger.LogInformation("Auto-closed {Count} cash shift(s)", closed);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // ما نوقفش الخدمة بسبب خطأ مؤقت (الداتابيز مثلًا)
                    _logger.LogError(ex, "Shift auto-close failed");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }
}
