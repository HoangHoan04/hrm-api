using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using HrmApi.Application.Features.Core;

namespace HrmApi.Infrastructure.Services;

/// <summary>Dùng chung cả ứng dụng: giữ đệm khóa công khai và token máy.</summary>
public sealed class CoreClient(CoreOptions options, IHttpClientFactory http, TimeProvider time) : ICoreClient, IDisposable
{
    public const string HttpClient = "core";
    private static readonly TimeSpan KeysLifetime = TimeSpan.FromHours(12);
    private static readonly TimeSpan KeysRetry = TimeSpan.FromMinutes(1);
    private static readonly JsonWebTokenHandler Handler = new() { MapInboundClaims = false };

    private readonly SemaphoreSlim _keysLock = new(1, 1);
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private IList<SecurityKey> _keys = [];
    private DateTimeOffset _keysAt;
    private DateTimeOffset _keysTriedAt;
    private (string Value, DateTimeOffset ExpiresAt)? _token;

    public async Task<ClaimsPrincipal> ExchangeCodeAsync(string code, string codeVerifier, string nonce, CancellationToken ct)
    {
        var json = await TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = options.RedirectUri!,
            ["code_verifier"] = codeVerifier,
        }, ct);
        var idToken = json.TryGetProperty("id_token", out var value) ? value.GetString() : null;
        var principal = idToken is null ? null : await ValidateAsync(idToken, ct);

        // Token gọi phân hệ có cùng bên nhận nên phải loại ra ở đây, giống như chiều ngược lại
        return principal?.FindFirstValue("nonce") == nonce && principal.FindFirstValue("token_use") != "module_call"
            ? principal! : throw new CoreUnavailableException("Core trả về thông tin đăng nhập không hợp lệ.");
    }

    public async Task<ClaimsPrincipal?> VerifyModuleCallAsync(string token, CancellationToken ct)
    {
        var principal = await ValidateAsync(token, ct);
        return principal?.FindFirstValue("token_use") == "module_call" ? principal : null;
    }

    public async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await MachineTokenAsync(ct);
            using var request = new HttpRequestMessage(method, $"{options.Server}/{path}")
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
                Content = body is null ? null : JsonContent.Create(body, options: JsonSerializerOptions.Web),
            };
            var (status, text) = await CallAsync(request, ct);
            if (status == 401 && attempt == 0)
            {
                // Core đổi khóa hoặc thu hồi token sớm: xin token mới rồi thử lại một lần
                _token = null;
                continue;
            }

            return status is >= 200 and < 300
                ? string.IsNullOrWhiteSpace(text) ? default : JsonSerializer.Deserialize<JsonElement>(text)
                : throw new CoreUnavailableException($"Core trả về {status}: {Short(text)}", status);
        }
    }

    public void Dispose()
    {
        _keysLock.Dispose();
        _tokenLock.Dispose();
    }

    private async Task<string> MachineTokenAsync(CancellationToken ct)
    {
        if (_token is { } cached && cached.ExpiresAt > time.GetUtcNow())
        {
            return cached.Value;
        }

        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_token is { } fresh && fresh.ExpiresAt > time.GetUtcNow())
            {
                return fresh.Value;
            }

            var json = await TokenAsync(new Dictionary<string, string> { ["grant_type"] = "client_credentials" }, ct);
            var token = json.GetProperty("access_token").GetString()!;
            var seconds = json.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 300;
            _token = (token, time.GetUtcNow().AddSeconds(Math.Max(seconds - 60, 0)));
            return token;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private async Task<JsonElement> TokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        var basic = $"{Uri.EscapeDataString(options.ClientId!)}:{Uri.EscapeDataString(options.ClientSecret!)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.Server}/connect/token")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(basic))) },
            Content = new FormUrlEncodedContent(form),
        };
        var (status, text) = await CallAsync(request, ct);
        return status == 200 ? JsonSerializer.Deserialize<JsonElement>(text) : throw new CoreUnavailableException($"Core không cấp token ({status}): {Short(text)}", status);
    }

    private async Task<ClaimsPrincipal?> ValidateAsync(string token, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var result = await Handler.ValidateTokenAsync(token, new TokenValidationParameters
            {
                ValidIssuer = options.Issuer,
                ValidAudience = options.ClientId,
                IssuerSigningKeys = await KeysAsync(attempt > 0, ct),
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = "name",
            });
            if (result.IsValid)
            {
                return new ClaimsPrincipal(result.ClaimsIdentity);
            }

            // Core vừa đổi khóa thì tải lại, tối đa một lần mỗi phút
            if (attempt > 0 || result.Exception is not SecurityTokenSignatureKeyNotFoundException || time.GetUtcNow() - _keysTriedAt < KeysRetry)
            {
                return null;
            }
        }
    }

    private async Task<IList<SecurityKey>> KeysAsync(bool reload, CancellationToken ct)
    {
        if (!reload && _keys.Count > 0 && time.GetUtcNow() - _keysAt < KeysLifetime)
        {
            return _keys;
        }

        await _keysLock.WaitAsync(ct);
        try
        {
            if (time.GetUtcNow() - _keysTriedAt < KeysRetry && _keys.Count > 0)
            {
                return _keys;
            }

            _keysTriedAt = time.GetUtcNow();
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{options.Server}/.well-known/jwks.json");
            var (status, text) = await CallAsync(request, ct);
            if (status == 200)
            {
                (_keys, _keysAt) = (new JsonWebKeySet(text).GetSigningKeys(), time.GetUtcNow());
            }

            return _keys.Count > 0 ? _keys : throw new CoreUnavailableException("Không đọc được khóa của Core.");
        }
        finally
        {
            _keysLock.Release();
        }
    }

    private async Task<(int Status, string Text)> CallAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            using var response = await http.CreateClient(HttpClient).SendAsync(request, ct);
            return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new CoreUnavailableException(e is TaskCanceledException ? "Core không trả lời." : $"Không gọi được Core: {e.Message}");
        }
    }

    private static string Short(string text) => text.Length > 300 ? text[..300] : text;
}
