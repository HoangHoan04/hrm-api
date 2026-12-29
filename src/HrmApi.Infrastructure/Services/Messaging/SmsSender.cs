using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Settings;
using HrmApi.Domain.Enums;

namespace HrmApi.Infrastructure.Services.Messaging;

public sealed class SmsSender(HttpClient http, ISecretProtector protector) : ISmsSender
{
    /// <summary>Tài liệu: https://developers.esms.vn/esms-api/ham-gui-tin/tin-nhan-sms-otp-cskh</summary>
    public const string EsmsUrl = "https://rest.esms.vn/MainService.svc/json/SendMultipleMessage_V4_post_json/";

    public async Task<string> SendAsync(SmsGatewayConfigEntity config, string phone, string message, CancellationToken cancellationToken = default)
    {
        var to = PhoneHelper.ToInternational(phone) ?? throw new MessageSendException($"Số điện thoại không hợp lệ: {phone}", permanent: true);
        return config.Provider == SmsProvider.Esms
            ? await SendEsmsAsync(config, to, message, cancellationToken)
            : await SendHttpAsync(config, to, message, cancellationToken);
    }

    private async Task<string> SendEsmsAsync(SmsGatewayConfigEntity config, string phone, string message, CancellationToken ct)
    {
        var url = string.IsNullOrWhiteSpace(config.ApiUrl) ? EsmsUrl : config.ApiUrl;
        using var response = await http.PostAsJsonAsync(url, new Dictionary<string, string>
        {
            ["ApiKey"] = protector.Unprotect(config.ApiKey),
            ["SecretKey"] = protector.Unprotect(config.SecretKey ?? string.Empty),
            ["Phone"] = phone,
            ["Content"] = message,
            ["Brandname"] = config.SenderId ?? string.Empty,
            ["SmsType"] = "2",
            ["IsUnicode"] = message.All(char.IsAscii) ? "0" : "1",
        }, ct);
        var body = await ReadAsync(response, "eSMS", ct);
        var code = Text(body, "CodeResult");
        return code == "100"
            ? Text(body, "SMSID")
            : throw new MessageSendException($"eSMS từ chối tin (mã {code}): {Text(body, "ErrorMessage")}", permanent: true);
    }

    private async Task<string> SendHttpAsync(SmsGatewayConfigEntity config, string phone, string message, CancellationToken ct)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, config.ApiUrl)
        {
            Content = JsonContent.Create(new { to = phone, from = config.SenderId, message }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", protector.Unprotect(config.ApiKey));
        using var response = await http.SendAsync(request, ct);
        return response.IsSuccessStatusCode
            ? $"HTTP {(int)response.StatusCode}"
            : throw new MessageSendException($"Cổng SMS trả về HTTP {(int)response.StatusCode}.");
    }

    internal static async Task<JsonElement> ReadAsync(HttpResponseMessage response, string service, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new MessageSendException($"{service} trả về HTTP {(int)response.StatusCode}.");
        }

        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new MessageSendException($"{service} trả về dữ liệu không đọc được.");
        }
    }

    internal static string Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value.ToString() : string.Empty;
}
