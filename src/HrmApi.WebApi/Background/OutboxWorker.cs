using HrmApi.Application.Common.Interfaces;

namespace HrmApi.WebApi.Background;

/// <summary>Gửi tin đang chờ mỗi 5 giây (Outbox:IntervalSeconds) và dọn tin cũ mỗi ngày.</summary>
public sealed class OutboxWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<OutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Outbox:Enabled", true))
        {
            return;
        }

        using PeriodicTimer timer = new(TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Outbox:IntervalSeconds", 5))));
        var purgedAt = DateTime.MinValue;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var dispatcher = scope.ServiceProvider.GetRequiredService<IOutboxDispatcher>();
                    while (await dispatcher.DispatchDueAsync(stoppingToken) > 0)
                    {
                    }

                    if (purgedAt < DateTime.UtcNow.AddDays(-1))
                    {
                        await dispatcher.PurgeAsync(stoppingToken);
                        purgedAt = DateTime.UtcNow;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Lỗi khi gửi tin trong hàng đợi.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Ứng dụng đang tắt
        }
    }
}
