using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Application.Common.Helpers;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class AuthTests(ApiFactory api)
{
    private static async Task<string?> MessageAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString();

    [Fact]
    public async Task Dang_nhap_giu_nguyen_cau_truc_phan_hoi()
    {
        var login = await api.CreateClient().PostJsonAsync("/api/v1/mobile/auth/login", new { username = "admin", password = ApiFactory.AdminPassword });
        Assert.Equal(login.GetProperty("token").GetString(), login.GetProperty("accessToken").GetString());
        foreach (var name in new[] { "refreshToken", "expiresIn", "roles", "permissions", "mustChangePassword" })
        {
            Assert.True(login.TryGetProperty(name, out _), name);
        }

        Assert.Equal("admin", login.GetProperty("user").GetProperty("username").GetString());
        Assert.Equal("ADMIN", login.GetProperty("user").GetProperty("role").GetString());
    }

    [Fact]
    public async Task Sai_mat_khau_tra_401_va_khoa_sau_5_lan()
    {
        var name = await api.CreateAccountAsync();
        var client = api.CreateClient();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/login", new { username = name, password = "sai" })).StatusCode);
        }

        var locked = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = name, password = ApiFactory.UserPassword });
        Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
        Assert.Contains("tạm thời bị khóa", await MessageAsync(locked));
    }

    [Fact]
    public async Task Lam_moi_phien_xoay_token_va_token_cu_het_hieu_luc()
    {
        var client = api.CreateClient();
        var login = await client.PostJsonAsync("/api/v1/auth/login", new { username = "admin", password = ApiFactory.AdminPassword });
        var old = login.GetProperty("refreshToken").GetString();
        var refreshed = await client.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = old });
        Assert.NotEqual(old, refreshed.GetProperty("refreshToken").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = old })).StatusCode);
    }

    [Fact]
    public async Task Bat_xac_thuc_hai_buoc_thi_dang_nhap_phai_co_ma()
    {
        var name = await api.CreateAccountAsync();
        var client = await api.LoginAsync(name, ApiFactory.UserPassword);
        var secret = (await client.PostJsonAsync("/api/v1/auth/2fa/setup", new { })).GetProperty("secret").GetString()!;
        await client.PostJsonAsync("/api/v1/auth/2fa/enable", new { code = Totp.Now(secret) });

        var anonymous = api.CreateClient();
        var step1 = await anonymous.PostJsonAsync("/api/v1/auth/login", new { username = name, password = ApiFactory.UserPassword });
        Assert.True(step1.GetProperty("requiresTwoFactor").GetBoolean());
        Assert.False(step1.TryGetProperty("accessToken", out _));

        var step2 = await anonymous.PostJsonAsync("/api/v1/auth/login", new { username = name, password = ApiFactory.UserPassword, code2fa = Totp.Now(secret) });
        Assert.NotEmpty(step2.GetProperty("accessToken").GetString()!);
    }

    [Fact]
    public async Task Ho_so_va_danh_sach_phien()
    {
        var admin = await api.LoginAsync();
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        Assert.Equal("admin", me.GetProperty("username").GetString());
        Assert.Equal(JsonValueKind.Null, me.GetProperty("stats").ValueKind);

        var sessions = await admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/sessions");
        Assert.Single(sessions.EnumerateArray(), s => s.GetProperty("isCurrent").GetBoolean());
    }
}

internal static class Totp
{
    /// <summary>Tính mã 6 số theo RFC 6238, độc lập với mã nguồn đang kiểm thử.</summary>
    public static string Now(string secret)
    {
        var counter = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        Array.Reverse(counter);
        var hash = System.Security.Cryptography.HMACSHA1.HashData(TotpHelper.FromBase32(secret), counter);
        var offset = hash[^1] & 0xf;
        var value = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (value % 1_000_000).ToString("D6");
    }
}
