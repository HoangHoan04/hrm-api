using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Features.Core;

namespace HrmApi.WebApi.Background;

/// <summary>
/// Khai báo HRM với Core, gửi nhân viên đổi thông tin mỗi phút và đủ danh sách mỗi ngày, chuyển thông báo sang hộp thư chung.
/// </summary>
public sealed class CoreWorker(IServiceScopeFactory scopes, CoreOptions options, ILogger<CoreWorker> logger) : BackgroundService
{
    private static readonly TimeSpan DeclareEvery = TimeSpan.FromHours(6);

    /// <summary>Lấy lùi lại một chút để không sót hồ sơ đang lưu đúng lúc đồng bộ.</summary>
    private static readonly TimeSpan Overlap = TimeSpan.FromMinutes(2);

    private DateTime _declaredAt = DateTime.MinValue;
    private DateOnly _fullOn = DateOnly.MinValue;
    private DateTime _syncedAt;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            do
            {
                // Mỗi việc chạy riêng, việc này lỗi không chặn việc kia
                await RunAsync(DeclareAsync, stoppingToken);
                await RunAsync(SyncDirectoryAsync, stoppingToken);
                await RunAsync((services, ct) => services.GetRequiredService<CoreLinkService>().SendNotificationsAsync(ct), stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Ứng dụng đang tắt
        }
    }

    private async Task DeclareAsync(IServiceProvider services, CancellationToken ct)
    {
        if (DateTime.UtcNow - _declaredAt > DeclareEvery)
        {
            await services.GetRequiredService<CoreLinkService>().DeclareAsync(ct);
            _declaredAt = DateTime.UtcNow;
        }
    }

    private async Task SyncDirectoryAsync(IServiceProvider services, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var today = BusinessDateHelper.Today();
        var full = _fullOn != today;
        await services.GetRequiredService<CoreDirectoryService>().SyncAsync(full ? null : _syncedAt - Overlap, ct);
        (_fullOn, _syncedAt) = (today, started);
    }

    private async Task RunAsync(Func<IServiceProvider, CancellationToken, Task> job, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await job(scope.ServiceProvider, ct);
        }
        catch (CoreUnavailableException e)
        {
            logger.LogWarning("Chưa làm việc được với Core, sẽ thử lại sau một phút: {Error}", e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Lỗi khi làm việc với Core, sẽ thử lại sau một phút.");
        }
    }
}
