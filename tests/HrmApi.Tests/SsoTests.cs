using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Web;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class SsoTests(ApiFactory api)
{
    private const string Sso = "/api/v1/auth/sso";

    private async Task<HttpResponseMessage> SignInAsync(HttpClient client, string email, string subject, bool verified = true, string? nonce = null)
    {
        var start = await client.PostJsonAsync($"{Sso}/google/start", new { });
        var query = HttpUtility.ParseQueryString(new Uri(start.GetProperty("authorizationUrl").GetString()!).Query);
        Assert.Equal("S256", query["code_challenge_method"]);
        var code = Guid.NewGuid().ToString("N");
        api.Internet.GoogleCodes[code] = new Dictionary<string, object>
        {
            ["sub"] = subject,
            ["email"] = email,
            ["email_verified"] = verified,
            ["hd"] = "congty.vn",
            ["nonce"] = nonce ?? query["nonce"]!,
        };
        return await client.PostAsJsonAsync($"{Sso}/google/callback", new { code, state = start.GetProperty("state").GetString() });
    }

    [Fact]
    public async Task Trang_thai_chi_bao_bat_khi_da_cau_hinh_du()
    {
        var status = await api.CreateClient().GetFromJsonAsync<JsonElement>($"{Sso}/status");
        Assert.True(status.GetProperty("google").GetProperty("enabled").GetBoolean());
        Assert.False(status.GetProperty("microsoft").GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task Email_da_xac_minh_duoc_lien_ket_va_lan_sau_khop_theo_ma_dinh_danh()
    {
        var name = await api.CreateAccountAsync("an.nguyen@congty.vn");
        var client = api.CreateClient();
        var first = await SignInAsync(client, "An.Nguyen@congty.vn", "g-1");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await (await SignInAsync(client, "doi-email@congty.vn", "g-1")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(name, second.GetProperty("user").GetProperty("username").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await SignInAsync(client, "an.nguyen@congty.vn", "g-khac")).StatusCode);
    }

    [Fact]
    public async Task Tu_choi_email_la_email_chua_xac_minh_va_nonce_sai()
    {
        await api.CreateAccountAsync("binh.tran@congty.vn");
        var client = api.CreateClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await SignInAsync(client, "nguoi-la@congty.vn", "g-2")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SignInAsync(client, "binh.tran@congty.vn", "g-3", verified: false)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(client, "binh.tran@congty.vn", "g-3", nonce: "gia")).StatusCode);
    }

    [Fact]
    public async Task Trang_thai_tu_che_bi_tu_choi()
    {
        var fake = JsonSerializer.Serialize(new { Purpose = "sso-state", Provider = "google", Nonce = "n", CodeVerifier = "v", ExpiresAt = DateTime.UtcNow.AddMinutes(5) });
        foreach (var state in new[] { fake, "enc1:khong-phai-base64", "enc1:AAAA", "" })
        {
            var response = await api.CreateClient().PostAsJsonAsync($"{Sso}/google/callback", new { code = "x", state });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task Tai_khoan_bat_hai_buoc_van_phai_nhap_ma()
    {
        var name = await api.CreateAccountAsync("chi.le@congty.vn");
        var client = await api.LoginAsync(name, ApiFactory.UserPassword);
        var secret = (await client.PostJsonAsync("/api/v1/auth/2fa/setup", new { })).GetProperty("secret").GetString()!;
        await client.PostJsonAsync("/api/v1/auth/2fa/enable", new { code = Totp.Now(secret) });

        var pending = await (await SignInAsync(client, "chi.le@congty.vn", "g-4")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(pending.GetProperty("requiresTwoFactor").GetBoolean());
        Assert.False(pending.TryGetProperty("accessToken", out _));
        var ticket = pending.GetProperty("ticket").GetString();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync($"{Sso}/verify-2fa", new { ticket, code2fa = "000000" })).StatusCode);
        var login = await client.PostJsonAsync($"{Sso}/verify-2fa", new { ticket, code2fa = Totp.Now(secret) });
        Assert.NotNull(login.GetProperty("accessToken").GetString());
    }
}
