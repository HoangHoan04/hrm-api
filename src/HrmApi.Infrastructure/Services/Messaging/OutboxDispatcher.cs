using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Features.Salaries;
using HrmApi.Domain.Entities.Notification;
using HrmApi.Domain.Enums;
using HrmApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmApi.Infrastructure.Services.Messaging;

/// <summary>Gửi tin trong hàng đợi. Lỗi tạm thời thì thử lại với khoảng cách tăng dần, quá số lần thì đánh dấu hỏng.</summary>
public sealed class OutboxDispatcher(
    ApplicationDbContext context,
    IHttpClientFactory httpClients,
    IEmailService email,
    ISmsSender sms,
    IZaloSender zalo,
    ISecretProtector protector,
    PayslipBuilder payslips,
    ILogger<OutboxDispatcher> logger) : IOutboxDispatcher
{
    public const string HttpClientName = "outbox";
    private const string ExpoPushUrl = "https://exp.host/--/api/v2/push/send";
    private const int BatchSize = 50;
    private static readonly TimeSpan ClaimTime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6)];

    public async Task<int> DispatchDueAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var due = await context.OutboxMessageEntities.AsNoTracking()
            .Where(x => x.Status == OutboxStatus.Pending && x.NextAttemptAt <= now)
            .OrderBy(x => x.NextAttemptAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);
        foreach (var message in due)
        {
            // Giữ chỗ trước khi gửi, để nhiều máy chủ cùng chạy không gửi trùng
            var claimed = await context.OutboxMessageEntities
                .Where(x => x.Id == message.Id && x.Status == OutboxStatus.Pending && x.Attempts == message.Attempts)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Attempts, message.Attempts + 1)
                    .SetProperty(x => x.NextAttemptAt, DateTime.UtcNow.Add(ClaimTime)), cancellationToken);
            if (claimed == 1)
            {
                await SendAsync(message, message.Attempts + 1, cancellationToken);
            }
        }

        return due.Count;
    }

    public async Task<int> PurgeAsync(CancellationToken cancellationToken = default)
    {
        var before = DateTime.UtcNow.AddDays(-30);
        return await context.OutboxMessageEntities
            .Where(x => x.Status != OutboxStatus.Pending && x.CreatedAt < before)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private async Task SendAsync(OutboxMessageEntity message, int attempt, CancellationToken ct)
    {
        string? error = null;
        var permanent = false;
        try
        {
            await (message.Channel switch
            {
                OutboxChannel.Email => SendEmailAsync(message, ct),
                OutboxChannel.Sms => SendSmsAsync(message, ct),
                OutboxChannel.Zalo => SendZaloAsync(message, ct),
                OutboxChannel.Push => SendPushAsync(message, ct),
                OutboxChannel.Webhook => SendWebhookAsync(message, ct),
                _ => throw new MessageSendException($"Kênh gửi không hỗ trợ: {message.Channel}", permanent: true),
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (MessageSendException ex)
        {
            (error, permanent) = (ex.Message, ex.Permanent);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Lỗi gửi tin {Id} qua kênh {Channel}", message.Id, message.Channel);
            error = ex.Message;
        }

        var status = error == null ? OutboxStatus.Sent : permanent || attempt > RetryDelays.Length ? OutboxStatus.Failed : OutboxStatus.Pending;
        var next = status == OutboxStatus.Pending ? DateTime.UtcNow.Add(RetryDelays[attempt - 1]) : DateTime.UtcNow;
        DateTime? sentAt = error == null ? DateTime.UtcNow : null;
        error = error?.Length > 1000 ? error[..1000] : error;
        await context.OutboxMessageEntities.Where(x => x.Id == message.Id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, status)
            .SetProperty(x => x.NextAttemptAt, next)
            .SetProperty(x => x.SentAt, sentAt)
            .SetProperty(x => x.LastError, error), CancellationToken.None);
    }

    private async Task SendEmailAsync(OutboxMessageEntity message, CancellationToken ct)
    {
        if (message.PayslipSalaryId is not { } salaryId)
        {
            await email.DeliverAsync(message.Recipient, message.Subject ?? string.Empty, message.Body);
            return;
        }

        var final = await context.SalaryEntities.AnyAsync(
            x => x.Id == salaryId && !x.IsDeleted && (x.Status == SalaryStatus.Approved || x.Status == SalaryStatus.Paid), ct);
        var file = final ? await payslips.BuildAsync(salaryId, ct) : null;
        if (file == null)
        {
            throw new MessageSendException("Phiếu lương đã bị hủy hoặc bị xóa trước khi gửi.", permanent: true);
        }

        await email.DeliverAsync(message.Recipient, message.Subject ?? string.Empty, message.Body, new EmailAttachment(file.FileName, "application/pdf", file.Content));
        await context.SalaryEntities.Where(x => x.Id == salaryId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.PayslipEmailedAt, DateTime.UtcNow), CancellationToken.None);
    }

    private async Task SendSmsAsync(OutboxMessageEntity message, CancellationToken ct)
    {
        var config = await context.SmsGatewayConfigEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && x.IsActive)
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            .FirstOrDefaultAsync(ct) ?? throw new MessageSendException("Chưa cấu hình cổng SMS.", permanent: true);
        await sms.SendAsync(config, message.Recipient, message.Body, ct);
    }

    private async Task SendZaloAsync(OutboxMessageEntity message, CancellationToken ct)
    {
        var configId = await context.ZaloOaConfigEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && x.IsActive)
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct) ?? throw new MessageSendException("Chưa cấu hình Zalo OA.", permanent: true);
        var data = JsonSerializer.Deserialize<Dictionary<string, string>>(message.Body) ?? [];
        await zalo.SendAsync(configId, message.Recipient, message.ExternalTemplateId ?? string.Empty, data, ct);
    }

    private async Task SendPushAsync(OutboxMessageEntity message, CancellationToken ct)
    {
        using var response = await httpClients.CreateClient(HttpClientName).PostAsJsonAsync(ExpoPushUrl, new
        {
            to = message.Recipient,
            title = message.Subject,
            body = message.Body,
            sound = "default",
            channelId = "default",
            data = new { type = message.EventType },
        }, ct);
        var body = await SmsSender.ReadAsync(response, "Expo", ct);
        if (!body.TryGetProperty("data", out var ticket) || SmsSender.Text(ticket, "status") == "ok")
        {
            return;
        }

        var reason = ticket.TryGetProperty("details", out var details) ? SmsSender.Text(details, "error") : string.Empty;
        if (reason == "DeviceNotRegistered")
        {
            await context.DeviceTokenEntities.Where(x => x.Token == message.Recipient)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false), ct);
        }

        throw new MessageSendException($"Expo từ chối thông báo: {SmsSender.Text(ticket, "message")}", permanent: reason == "DeviceNotRegistered");
    }

    private async Task SendWebhookAsync(OutboxMessageEntity message, CancellationToken ct)
    {
        var subscription = await context.WebhookSubscriptionEntities.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == message.WebhookSubscriptionId && !x.IsDeleted && x.IsActive, ct)
            ?? throw new MessageSendException("Webhook đã bị xóa hoặc đã tắt.", permanent: true);
        using HttpRequestMessage request = new(HttpMethod.Post, message.Recipient)
        {
            Content = new StringContent(message.Body, Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
        };
        request.Headers.TryAddWithoutValidation("X-Webhook-Id", message.Id.ToString());
        request.Headers.TryAddWithoutValidation("X-Webhook-Event", message.EventType);
        if (!string.IsNullOrEmpty(subscription.Secret))
        {
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            request.Headers.TryAddWithoutValidation("X-Webhook-Signature", $"t={timestamp},v1={Sign(protector.Unprotect(subscription.Secret), timestamp, message.Body)}");
        }

        using var response = await httpClients.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new MessageSendException($"Máy nhận trả về HTTP {(int)response.StatusCode}.");
        }
    }

    /// <summary>HMAC-SHA256 của "{timestamp}.{body}", dạng hex chữ thường.</summary>
    public static string Sign(string secret, long timestamp, string body)
        => Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}")));
}
