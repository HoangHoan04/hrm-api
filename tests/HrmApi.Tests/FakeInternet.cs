using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace HrmApi.Tests;

public sealed record SentRequest(Uri Url, string Body, Dictionary<string, string> Headers);

/// <summary>Đóng vai Google, eSMS, Zalo, Expo và máy nhận webhook, ghi lại mọi yêu cầu.</summary>
public sealed class FakeInternet : HttpMessageHandler
{
    public const string ClientId = "client-thu";
    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "khoa-thu" };

    public ConcurrentQueue<SentRequest> Requests { get; } = new();

    /// <summary>Mã ủy quyền tới nội dung ID token mà "Google" sẽ trả.</summary>
    public ConcurrentDictionary<string, Dictionary<string, object>> GoogleCodes { get; } = new();

    public HttpStatusCode WebhookStatus { get; set; } = HttpStatusCode.OK;

    public IEnumerable<SentRequest> SentTo(string host) => Requests.Where(x => x.Url.Host == host);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue(new SentRequest(request.RequestUri!, body, request.Headers.ToDictionary(x => x.Key, x => string.Join(",", x.Value))));
        return request.RequestUri!.Host switch
        {
            "accounts.google.com" => Json(new
            {
                issuer = "https://accounts.google.com",
                authorization_endpoint = "https://accounts.google.com/o/oauth2/v2/auth",
                token_endpoint = "https://oauth2.googleapis.com/token",
                jwks_uri = "https://www.googleapis.com/oauth2/v3/certs",
            }),
            "www.googleapis.com" => Json(new { keys = new[] { PublicKey() } }),
            "oauth2.googleapis.com" => RedeemGoogleCode(body),
            "rest.esms.vn" => Json(new { CodeResult = body.Contains("84900000000") ? "99" : "100", SMSID = "sms-1", ErrorMessage = "Lỗi thử" }),
            "oauth.zaloapp.com" => Json(new { access_token = "zalo-moi", refresh_token = "refresh-moi", expires_in = "90000" }),
            "business.openapi.zalo.me" => Json(new { error = 0, data = new { msg_id = "zns-1" } }),
            "econtract.test" => Json(request.Method == HttpMethod.Post ? new { id = JsonDocument.Parse(body).RootElement.GetProperty("reference").GetString(), signUrl = "https://econtract.test/ky" }
                : new { id = "", status = "DECLINED", message = "Nhân viên từ chối ký" }),
            "exp.host" => Json(new { data = new { status = "ok", id = "push-1" } }),
            _ => new HttpResponseMessage(WebhookStatus),
        };
    }

    private object PublicKey()
    {
        var parameters = _key.Rsa.ExportParameters(false);
        return new { kty = "RSA", use = "sig", alg = "RS256", kid = _key.KeyId, n = Base64UrlEncoder.Encode(parameters.Modulus), e = Base64UrlEncoder.Encode(parameters.Exponent) };
    }

    private HttpResponseMessage RedeemGoogleCode(string body)
    {
        var code = body.Split('&').Select(x => x.Split('=')).First(x => x[0] == "code")[1];
        if (!GoogleCodes.TryRemove(code, out var claims))
        {
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://accounts.google.com",
            Audience = ClientId,
            Claims = claims,
            Subject = new ClaimsIdentity(),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        });
        return Json(new { id_token = token });
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json"),
    };
}
