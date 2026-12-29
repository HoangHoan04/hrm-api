using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HrmApi.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace HrmApi.Infrastructure.Security;

/// <summary>OpenID Connect với Google và Microsoft: mã ủy quyền kèm PKCE.</summary>
public sealed class SsoIdentityProvider(IConfiguration configuration, IHttpClientFactory httpClients, ILogger<SsoIdentityProvider> logger) : ISsoIdentityProvider
{
    private readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> _metadata = new();

    public bool IsEnabled(string provider) => Find(provider) != null;

    public async Task<string> BuildAuthorizationUrlAsync(string provider, string state, string nonce, string codeVerifier, CancellationToken ct)
    {
        var options = Require(provider);
        var metadata = await GetMetadataAsync(options, ct);
        Dictionary<string, string> query = new()
        {
            ["client_id"] = options.ClientId,
            ["redirect_uri"] = options.RedirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid email profile",
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier))),
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        };
        return metadata.AuthorizationEndpoint + "?" + string.Join("&", query.Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value)}"));
    }

    public async Task<SsoIdentity> RedeemAsync(string provider, string code, string nonce, string codeVerifier, CancellationToken ct)
    {
        var options = Require(provider);
        var metadata = await GetMetadataAsync(options, ct);
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["client_id"] = options.ClientId,
            ["client_secret"] = options.ClientSecret,
            ["code"] = code,
            ["code_verifier"] = codeVerifier,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = options.RedirectUri,
        });
        using var response = await httpClients.CreateClient().PostAsync(metadata.TokenEndpoint, form, ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("{Provider} từ chối đổi mã đăng nhập: HTTP {Status}", provider, (int)response.StatusCode);
            throw Rejected();
        }

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var idToken = body.RootElement.TryGetProperty("id_token", out var value) ? value.GetString() : null;
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidIssuer = metadata.Issuer,
            ValidAudience = options.ClientId,
            IssuerSigningKeys = metadata.SigningKeys,
        });
        if (!result.IsValid || result.SecurityToken is not JsonWebToken token || Claim(token, "nonce") != nonce)
        {
            logger.LogWarning(result.Exception, "ID token của {Provider} không hợp lệ", provider);
            throw Rejected();
        }

        return provider == SsoProvider.Google ? FromGoogle(token) : FromMicrosoft(token);
    }

    /// <summary>Google chỉ bảo đảm chủ sở hữu với gmail.com hoặc email thuộc Workspace (có hd).</summary>
    private static SsoIdentity FromGoogle(JsonWebToken token)
    {
        var email = Claim(token, "email");
        var trusted = string.Equals(Claim(token, "email_verified"), "true", StringComparison.OrdinalIgnoreCase)
            && (email?.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) == true || Claim(token, "hd") != null);
        return new SsoIdentity(token.Subject, trusted ? email : null);
    }

    /// <summary>Chỉ nhận đúng tenant của công ty (đã kiểm qua issuer), nên tên đăng nhập do quản trị tenant cấp là tin được.</summary>
    private static SsoIdentity FromMicrosoft(JsonWebToken token) => new(Claim(token, "oid") ?? token.Subject, Claim(token, "preferred_username"));

    private static string? Claim(JsonWebToken token, string type)
        => token.TryGetPayloadValue<object>(type, out var value) ? value?.ToString() : null;

    private Task<OpenIdConnectConfiguration> GetMetadataAsync(ProviderOptions options, CancellationToken ct)
        => _metadata.GetOrAdd(options.Authority, authority => new ConfigurationManager<OpenIdConnectConfiguration>(
            $"{authority.TrimEnd('/')}/.well-known/openid-configuration",
            new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(httpClients.CreateClient())))
        .GetConfigurationAsync(ct);

    private ProviderOptions Require(string provider) => Find(provider) ?? throw AppException.NotFound("Cách đăng nhập này chưa được bật.");

    private ProviderOptions? Find(string provider)
    {
        var name = provider switch { SsoProvider.Google => "Google", SsoProvider.Microsoft => "Microsoft", _ => null };
        var section = configuration.GetSection($"Authentication:{name}");
        if (name == null || !section.GetValue<bool>("Enabled"))
        {
            return null;
        }

        var tenant = section["TenantId"];

        // Tenant dùng chung (common, organizations) nhận tài khoản của mọi công ty, nên coi như chưa cấu hình
        var authority = name == "Google" ? "https://accounts.google.com"
            : Guid.TryParse(tenant, out _) ? $"https://login.microsoftonline.com/{tenant}/v2.0"
            : null;

        ProviderOptions options = new(authority ?? "", section["ClientId"] ?? "", section["ClientSecret"] ?? "", section["RedirectUri"] ?? "");
        return options.Authority.Length > 0 && options.ClientId.Length > 0 && options.ClientSecret.Length > 0 && options.RedirectUri.Length > 0 ? options : null;
    }

    private static AppException Rejected() => AppException.Unauthorized("Không xác nhận được tài khoản. Vui lòng đăng nhập lại.");

    private sealed record ProviderOptions(string Authority, string ClientId, string ClientSecret, string RedirectUri);
}
