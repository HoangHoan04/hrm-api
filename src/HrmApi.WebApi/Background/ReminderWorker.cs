using HrmApi.Application.Features.Notifications;
using HrmApi.Application.Features.Processes;
using MediatR;

namespace HrmApi.WebApi.Background;

/// <summary>Gửi lời nhắc cần đúng giờ (chưa chấm công, sinh nhật), chạy mỗi 5 phút.</summary>
public sealed class ReminderWorker(IServiceScopeFactory scopes, ILogger<ReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(TimeSpan.FromMinutes(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                int sent = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new SendRemindersCommand(), stoppingToken);
                sent += await scope.ServiceProvider.GetRequiredService<EmployeeProcessService>().RunAsync(stoppingToken);
                if (sent > 0)
                {
                    logger.LogInformation("Đã gửi {Count} lời nhắc.", sent);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Gửi lời nhắc bị lỗi.");
            }
        }
    }
}
