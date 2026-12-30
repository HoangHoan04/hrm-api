using System.Net;
using System.Net.Http.Json;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class ErrorTests(ApiFactory api)
{
    [Fact]
    public async Task Loi_nghiep_vu_tra_400_kem_thong_diep_dang_van_ban()
    {
        var admin = await api.LoginAsync();
        var response = await admin.PostAsJsonAsync("/api/v1/ip-allowlist/create", new { cidrOrIp = "" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("IP/CIDR là bắt buộc.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Chua_dang_nhap_thi_401()
    {
        var response = await api.CreateClient().PostAsJsonAsync("/api/v1/ip-allowlist/pagination", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
