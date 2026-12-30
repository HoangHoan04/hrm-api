using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using HrmApi.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace HrmApi.Tests;

/// <summary>Core giả: có khóa ký riêng, kiểm tra PKCE và mật khẩu client như Core thật, ghi lại những gì HRM gọi sang.</summary>
internal sealed class FakeCore : HttpMessageHandler
{
    public const string Url = "https://core.test";
    public const string ClientId = "thoho-hrm";
    private const string Secret = "bi-mat+thu/1";
    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "k1" };

    public List<(string Path, JsonElement Body)> Calls { get; } = [];
    public List<object> CustomFields { get; } = [];
    public Dictionary<string, object> IdClaims { get; set; } = [];
    public string? Challenge { get; set; }
    public bool Down { get; set; }

    public static WebApplicationFactory<Program> Attach(ApiFactory api, FakeCore core) => api.WithWebHostBuilder(b =>
    {
        b.UseSetting("Core:Url", Url);
        b.UseSetting("Core:ClientId", ClientId);
        b.UseSetting("Core:ClientSecret", Secret);
        b.UseSetting("Core:RedirectUri", "https://hrm.test/api/auth/core/callback");
        b.UseSetting("Core:WebUrl", "https://hrm.test");
        b.ConfigureTestServices(s =>
        {
            s.AddHttpClient(CoreClient.HttpClient).ConfigurePrimaryHttpMessageHandler(() => core);

            // Bài thử tự gọi từng việc, không để tiến trình nền xen vào
            s.Remove(s.Single(d => d.ImplementationType == typeof(HrmApi.WebApi.Background.CoreWorker)));
        });
    });

    public string Token(string act, string? sub = null, string use = "module_call", string audience = ClientId, int minutes = 2, SecurityKey? key = null) =>
        Sign(new() { ["token_use"] = use, ["act"] = act, ["sub"] = sub ?? "core" }, audience, minutes, key);

    public string Sign(Dictionary<string, object> claims, string audience, int minutes, SecurityKey? key = null) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = Url,
        Audience = audience,
        IssuedAt = DateTime.UtcNow.AddMinutes(-10),
        NotBefore = DateTime.UtcNow.AddMinutes(-10),
        Expires = DateTime.UtcNow.AddMinutes(minutes),
        Claims = claims,
        SigningCredentials = new SigningCredentials(key ?? _key, SecurityAlgorithms.RsaSha256),
    });

    protected override void Dispose(bool disposing)
    {
        // HttpClientFactory hủy handler theo chu kỳ; Core giả sống tới hết bài thử
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Down)
        {
            throw new HttpRequestException("mất mạng");
        }

        var path = request.RequestUri!.AbsolutePath;
        var text = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        if (path == "/.well-known/jwks.json")
        {
            var p = _key.Rsa.ExportParameters(false);
            return Json(new { keys = new[] { new { kty = "RSA", use = "sig", kid = _key.KeyId, alg = "RS256", n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) } } });
        }

        if (path == "/connect/token")
        {
            var basic = Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.Authorization!.Parameter!)).Split(':').Select(Uri.UnescapeDataString);
            if (!basic.SequenceEqual([ClientId, Secret]))
            {
                return Json(new { error = "invalid_client" }, 401);
            }

            var form = HttpUtility.ParseQueryString(text);
            if (form["grant_type"] == "client_credentials")
            {
                return Json(new { access_token = "token-may", expires_in = 600 });
            }

            var valid = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!))) == Challenge && form["code"] == "ma-dung"
                && form["redirect_uri"] == "https://hrm.test/api/auth/core/callback";
            return valid ? Json(new { access_token = "x", id_token = Sign(IdClaims, ClientId, 5) }) : Json(new { error = "invalid_grant" }, 400);
        }

        if (request.Headers.Authorization is not { Scheme: "Bearer", Parameter: "token-may" })
        {
            return Json(new { code = "AUTH" }, 401);
        }

        Calls.Add((path, text.Length > 0 ? JsonDocument.Parse(text).RootElement : default));
        return path switch
        {
            "/api/module/custom-fields" => Json(new { version = "1", fields = CustomFields }),
            "/api/directory/sync" => Json(new { created = 0, errors = Array.Empty<object>() }),
            _ when path.EndsWith("/apps", StringComparison.Ordinal) => Json(new
            {
                items = new[] { new { code = "CRM", name = "CRM", url = "https://crm.test" }, new { code = "HRM", name = "HRM", url = "https://hrm.test" }, new { code = "X", name = "X", url = "javascript:alert(1)" } },
            }),
            _ => Json(new { ok = true }),
        };
    }

    private static HttpResponseMessage Json(object body, int status = 200) => new((HttpStatusCode)status) { Content = JsonContent.Create(body) };
}

internal static class CoreCalls
{
    public static HttpClient WithToken(this HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
