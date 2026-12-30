using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Settings;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Infrastructure.Services.Messaging;

/// <summary>Zalo Notification Service. Access token chỉ sống khoảng 25 giờ nên tự làm mới bằng refresh token.</summary>
public sealed class ZaloSender(HttpClient http, IApplicationDbContext context, ISecretProtector protector) : IZaloSender
{
    private const string TokenUrl = "https://oauth.zaloapp.com/v4/oa/access_token";
    private const string SendUrl = "https://business.openapi.zalo.me/message/template";

    /// <summary>Refresh token của Zalo chỉ dùng được một lần, nên không để hai luồng cùng làm mới.</summary>
    private static readonly SemaphoreSlim RefreshLock = new(1, 1);

    public async Task<string> SendAsync(Guid configId, string phone, string templateId, IReadOnlyDictionary<string, string> data, CancellationToken cancellationToken = default)
    {
        var to = PhoneHelper.ToInternational(phone) ?? throw new MessageSendException($"Số điện thoại không hợp lệ: {phone}", permanent: true);
        using HttpRequestMessage request = new(HttpMethod.Post, SendUrl)
        {
            Content = JsonContent.Create(new
            {
                phone = to,
                template_id = templateId,
                template_data = data,
                tracking_id = Guid.NewGuid().ToString("N"),
            }),
        };
        request.Headers.TryAddWithoutValidation("access_token", await GetAccessTokenAsync(configId, cancellationToken));
        using var response = await http.SendAsync(request, cancellationToken);
        var body = await SmsSender.ReadAsync(response, "Zalo", cancellationToken);
        var error = SmsSender.Text(body, "error");
        if (error != "0")
        {
            if (error == "-124")
            {
                // Token hết hiệu lực: đánh dấu để lần gửi sau làm mới
                await context.ZaloOaConfigEntities.Where(x => x.Id == configId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.AccessTokenExpiresAt, DateTime.UtcNow), cancellationToken);
            }

            throw new MessageSendException($"Zalo từ chối tin (mã {error}): {SmsSender.Text(body, "message")}");
        }

        return body.TryGetProperty("data", out var result) ? SmsSender.Text(result, "msg_id") : string.Empty;
    }

    private async Task<string> GetAccessTokenAsync(Guid configId, CancellationToken ct)
    {
        await RefreshLock.WaitAsync(ct);
        try
        {
            var config = await context.ZaloOaConfigEntities.FirstOrDefaultAsync(x => x.Id == configId && !x.IsDeleted, ct)
                ?? throw new MessageSendException("Không tìm thấy cấu hình Zalo OA.", permanent: true);
            if (!string.IsNullOrEmpty(config.AccessToken) && (config.AccessTokenExpiresAt == null || config.AccessTokenExpiresAt > DateTime.UtcNow.AddMinutes(5)))
            {
                return protector.Unprotect(config.AccessToken);
            }

            return await RefreshAsync(config, ct);
        }
        finally
        {
            RefreshLock.Release();
        }
    }

    private async Task<string> RefreshAsync(ZaloOaConfigEntity config, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(config.RefreshToken))
        {
            throw new MessageSendException("Zalo OA chưa có refresh token.", permanent: true);
        }

        using HttpRequestMessage request = new(HttpMethod.Post, TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["app_id"] = config.AppId,
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = protector.Unprotect(config.RefreshToken),
            }),
        };
        request.Headers.TryAddWithoutValidation("secret_key", protector.Unprotect(config.SecretKey));
        using var response = await http.SendAsync(request, ct);
        var body = await SmsSender.ReadAsync(response, "Zalo", ct);
        var accessToken = SmsSender.Text(body, "access_token");
        if (accessToken.Length == 0)
        {
            throw new MessageSendException($"Không làm mới được token Zalo: {SmsSender.Text(body, "error_description")}");
        }

        config.AccessToken = protector.Protect(accessToken);
        var refreshToken = SmsSender.Text(body, "refresh_token");
        if (refreshToken.Length > 0)
        {
            config.RefreshToken = protector.Protect(refreshToken);
        }

        config.AccessTokenExpiresAt = DateTime.UtcNow.AddSeconds(int.TryParse(SmsSender.Text(body, "expires_in"), out var seconds) ? seconds : 3600);
        config.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return accessToken;
    }
}
