using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Web;
using HrmApi.Application.Features.Core;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Entities.Notification;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Entities.Recruitment;
using HrmApi.Domain.Enums;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class CoreTests(ApiFactory api) : IDisposable
{
    private const string Root = "/api/core/v1";
    private readonly FakeCore _core = new();
    private WebApplicationFactory<Program>? _app;

    private WebApplicationFactory<Program> App => _app ??= FakeCore.Attach(api, _core);

    public void Dispose() => _app?.Dispose();

    private HttpClient As(string? coreUserId = null) => App.CreateClient().WithToken(_core.Token(coreUserId == null ? "service" : "user", coreUserId));

    private async Task<string> LinkAsync(string username)
    {
        var id = Guid.NewGuid().ToString();
        await api.WithDbAsync(db => db.UserEntities.Where(u => u.Username == username).ExecuteUpdateAsync(s => s.SetProperty(u => u.CoreUserId, id)));
        return id;
    }

    private async Task<JsonElement> SyncAsync(object user) => (await As().PostJsonAsync($"{Root}/users/sync", new { users = new[] { user } })).GetProperty("results")[0];

    private async Task<(HttpClient Client, string Location)> SignInAsync(string sub, string email, string code = "ma-dung", string? sid = null, string? nonce = null)
    {
        var client = App.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://hrm.test") });
        var start = await client.GetAsync("/api/auth/core/start?returnUrl=/payroll/run");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var query = HttpUtility.ParseQueryString(start.Headers.Location!.Query);
        _core.Challenge = query["code_challenge"];
        _core.IdClaims = new() { ["sub"] = sub, ["email"] = email, ["email_verified"] = true, ["nonce"] = nonce ?? query["nonce"]!, ["sid"] = sid ?? "phien-core" };
        var back = await client.GetAsync($"/api/auth/core/callback?code={code}&state={query["state"]}");
        return (client, back.Headers.Location!.ToString());
    }

    private static string Fragment(string location, string name) => HttpUtility.ParseQueryString(location[(location.IndexOf('#') + 1)..])[name] ?? "";

    [Fact]
    public async Task Chua_cau_hinh_thi_an_dang_nhap_core_va_dong_cac_duong_dan()
    {
        var client = api.CreateClient();
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/auth/core/info")).GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/auth/core/start")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Root}/manifest")).StatusCode);
    }

    [Fact]
    public async Task Dang_nhap_mot_lan_khop_email_ve_chi_dung_mot_lan_va_dang_xuat_o_core_huy_phien()
    {
        var email = $"{Guid.NewGuid():N}@congty.vn";
        var username = await api.CreateAccountAsync(email);
        var (client, location) = await SignInAsync("core-1", email.ToUpperInvariant());
        Assert.StartsWith("https://hrm.test/auth/core#ticket=", location);
        Assert.Equal("/payroll/run", Fragment(location, "returnUrl"));
        var ticket = Fragment(location, "ticket");

        // Vé bị lộ cũng không dùng được ở trình duyệt khác
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.CreateClient().PostAsJsonAsync("/api/v1/auth/core/ticket", new { ticket })).StatusCode);
        var session = await client.PostJsonAsync("/api/v1/auth/core/ticket", new { ticket });
        Assert.Equal(username, session.GetProperty("user").GetProperty("username").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/core/ticket", new { ticket })).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);

        // Làm mới token rồi đăng xuất ở Core: token cũ và mới đều hết dùng được
        var renewed = await client.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = session.GetProperty("refreshToken").GetString() });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        await As().PostJsonAsync($"{Root}/logout", new { coreUserId = "core-1", sid = "phien-khac" });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        await As().PostJsonAsync($"{Root}/logout", new { coreUserId = "core-1", sid = "phien-core" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", renewed.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Dang_nhap_sai_ma_sai_nonce_hoac_nguoi_la_deu_bi_tu_choi()
    {
        Assert.NotEqual("", Fragment((await SignInAsync("la", "nguoi-la@congty.vn")).Location, "error"));
        var email = $"{Guid.NewGuid():N}@congty.vn";
        await api.CreateAccountAsync(email);
        Assert.NotEqual("", Fragment((await SignInAsync("sai-ma", email, code: "sai")).Location, "error"));
        Assert.NotEqual("", Fragment((await SignInAsync("sai-nonce", email, nonce: "gia")).Location, "error"));
        _core.Down = true;
        Assert.NotEqual("", Fragment((await SignInAsync("mat-mang", email)).Location, "error"));
    }

    [Fact]
    public async Task Token_goi_phan_he_phai_dung_loai_dung_noi_nhan_va_con_han()
    {
        async Task<HttpStatusCode> Get(string path, string token) => (await App.CreateClient().WithToken(token).GetAsync($"{Root}/{path}")).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await Get("manifest", _core.Token("service")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("manifest", _core.Token("user", "x")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("manifest", _core.Token("service", use: "id")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("manifest", _core.Token("service", audience: "thoho-crm")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("manifest", _core.Token("service", minutes: -2)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("manifest", _core.Token("service", key: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k1" })));
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("search?q=ab", _core.Token("service")));
        var stranger = await As("khong-co").GetAsync($"{Root}/approvals");
        Assert.Equal(HttpStatusCode.Forbidden, stranger.StatusCode);
        Assert.Equal("NO_ACCOUNT", (await stranger.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Khoa_o_core_thi_dang_dung_cung_bi_day_ra_va_mo_lai_khong_dung_tai_khoan_hrm_tu_khoa()
    {
        var company = await api.CompanyAsync();
        var (employeeId, username) = await api.EmployeeAsync(company);
        var code = await api.WithDbAsync(db => db.EmployeeEntities.Where(e => e.Id == employeeId).Select(e => e.Code).SingleAsync());
        var client = await api.LoginAsync(username, ApiFactory.UserPassword);
        var id = Guid.NewGuid().ToString();
        Assert.True((await SyncAsync(new { coreUserId = id, employeeCode = code, status = "ACTIVE", roles = (string[]?)null })).GetProperty("ok").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);

        await SyncAsync(new { coreUserId = id, employeeCode = code, status = "LOCKED" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        await SyncAsync(new { coreUserId = id, employeeCode = code, status = "ACTIVE" });
        client = await api.LoginAsync(username, ApiFactory.UserPassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);

        await api.WithDbAsync(db => db.UserEntities.Where(u => u.Username == username).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false)));
        Assert.Contains("đang bị khóa", (await SyncAsync(new { coreUserId = id, status = "ACTIVE" })).GetProperty("warning").GetString());
    }

    [Fact]
    public async Task Dong_bo_vai_tro_giu_vai_tro_gan_tay_va_khong_ha_quan_tri_cuoi_cung()
    {
        var company = await api.CompanyAsync();
        var (_, username) = await api.EmployeeAsync(company);
        var id = await LinkAsync(username);
        async Task<List<string>> Roles() => await api.WithDbAsync(db => db.UserRoleEntities.Where(r => r.User!.Username == username && !r.IsDeleted).Select(r => r.Role.Code).OrderBy(c => c).ToListAsync());
        var first = await SyncAsync(new { coreUserId = id, roles = new[] { "HR", "KHONG_CO" } });
        Assert.Contains("KHONG_CO", first.GetProperty("warning").GetString());
        Assert.Equal(["EMPLOYEE", "HR"], await Roles());
        await SyncAsync(new { coreUserId = id, roles = (string[]?)null });
        Assert.Equal(["EMPLOYEE", "HR"], await Roles());
        await SyncAsync(new { coreUserId = id, roles = Array.Empty<string>() });
        Assert.Equal(["EMPLOYEE"], await Roles());

        var admin = await LinkAsync("admin");
        Assert.Contains("quản trị viên cuối cùng", (await SyncAsync(new { coreUserId = admin, status = "DISABLED" })).GetProperty("warning").GetString());
        Assert.NotNull(await api.LoginAsync());

        // Người lạ thì có tài khoản mới nhưng không đăng nhập được bằng mật khẩu
        var fresh = Guid.NewGuid().ToString();
        var email = $"{Guid.NewGuid():N}@congty.vn";
        Assert.True((await SyncAsync(new { coreUserId = fresh, email, fullName = "Mới", status = "ACTIVE" })).GetProperty("ok").GetBoolean());
        await SyncAsync(new { coreUserId = fresh, email, fullName = "Mới", status = "ACTIVE" });
        Assert.Equal(1, await api.WithDbAsync(db => db.UserEntities.CountAsync(u => u.CoreUserId == fresh && u.Email == email)));
    }

    [Fact]
    public async Task Hop_duyet_chung_chi_hien_don_duoc_duyet_va_chong_gui_trung()
    {
        var company = await api.CompanyAsync();
        var (hr, hrUser) = await api.EmployeeAsync(company, "HR");
        var (staff, staffUser) = await api.EmployeeAsync(company);
        Task<Guid> Leave(Guid employeeId) => api.WithDbAsync(async db =>
        {
            RegisterDayOffEntity leave = new() { EmployeeId = employeeId, CompanyId = company, FromDate = new(2027, 3, 1), ToDate = new(2027, 3, 1), TotalDays = 1, Reason = "Việc nhà" };
            db.Add(leave);
            await db.SaveChangesAsync();
            return leave.Id;
        });
        var (id, own, second) = (await Leave(staff), await Leave(hr), await Leave(staff));
        var (approver, employee) = (As(await LinkAsync(hrUser)), As(await LinkAsync(staffUser)));

        var list = await approver.GetFromJsonAsync<JsonElement>($"{Root}/approvals?pageSize=200");
        var ids = list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()).ToList();
        Assert.Contains($"LEAVE:{id}", ids);
        Assert.DoesNotContain($"LEAVE:{own}", ids);
        Assert.Equal(0, (await employee.GetFromJsonAsync<JsonElement>($"{Root}/approvals")).GetProperty("total").GetInt32());

        Task<HttpResponseMessage> Decide(HttpClient who, Guid leave, string action, string? comment, string? key = null) =>
            who.PostAsJsonAsync($"{Root}/approvals/LEAVE:{leave}/decide", new { action, comment, idempotencyKey = key });
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(employee, id, "APPROVE", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Decide(approver, id, "REJECT", " ")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Decide(approver, id, "APPROVE", null, "k1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Decide(approver, id, "APPROVE", null, "k1")).StatusCode);
        var again = await Decide(approver, id, "APPROVE", null, "k2");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("ALREADY_DECIDED", (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Decide(approver, second, "REJECT", "Thiếu người")).StatusCode);
        Assert.Equal(DayOffStatus.APPROVED, await api.WithDbAsync(db => db.RegisterDayOffEntities.Where(l => l.Id == id).Select(l => l.Status).SingleAsync()));

        var done = (await approver.GetFromJsonAsync<JsonElement>($"{Root}/approvals?view=DONE")).GetProperty("items").EnumerateArray()
            .ToDictionary(i => i.GetProperty("id").GetString()!, i => i.GetProperty("status").GetString());
        Assert.Equal("APPROVED", done[$"LEAVE:{id}"]);
        Assert.Equal("REJECTED", done[$"LEAVE:{second}"]);
    }

    [Fact]
    public async Task Chi_so_tim_kiem_va_bo_du_lieu_theo_dung_quyen()
    {
        var company = await api.CompanyAsync();
        var word = Guid.NewGuid().ToString("N")[..8];
        var (_, hrUser) = await api.EmployeeAsync(company, "HR");
        var (staff, staffUser) = await api.EmployeeAsync(company, configure: e => (e.FullName, e.JoinDate) = ($"Trần {word}", new DateTime(2031, 5, 10, 0, 0, 0, DateTimeKind.Utc)));
        await api.WithDbAsync(async db =>
        {
            db.Add(new SalaryEntity { EmployeeId = staff, CompanyId = company, Year = 2031, Month = 5, PeriodCode = "2031-05", Status = SalaryStatus.Approved, GrossSalary = 12_000_000, NetSalary = 10_000_000 });
            return await db.SaveChangesAsync();
        });
        var (hr, employee) = (As(await LinkAsync(hrUser)), As(await LinkAsync(staffUser)));

        var metrics = (await hr.GetFromJsonAsync<JsonElement>($"{Root}/metrics?from=2031-05-01&to=2031-05-31")).GetProperty("metrics").EnumerateArray()
            .ToDictionary(m => m.GetProperty("code").GetString()!, m => m.GetProperty("value").GetDecimal());
        Assert.Equal(1, metrics["new_hires"]);
        Assert.Equal(12_000_000, metrics["payroll_cost"]);

        Assert.Equal($"Trần {word}", (await hr.GetFromJsonAsync<JsonElement>($"{Root}/search?q={word}")).GetProperty("items")[0].GetProperty("title").GetString());

        // Nhân viên thường không thấy lương của người khác qua bộ dữ liệu
        var other = await api.EmployeeAsync(company);
        await api.WithDbAsync(async db =>
        {
            db.Add(new SalaryEntity { EmployeeId = other.Id, CompanyId = company, Year = 2031, Month = 5, PeriodCode = "2031-05", Status = SalaryStatus.Approved, GrossSalary = 99, NetSalary = 99 });
            return await db.SaveChangesAsync();
        });
        var query = new
        {
            groupBy = new[] { new { field = "month", interval = "MONTH" } },
            aggregates = new[] { new { field = "gross", fn = "SUM", @as = "total" } },
            filters = new[] { new { field = "month", op = "BETWEEN", value = new[] { "2031-05-01", "2031-05-31" } } },
        };
        var row = (await hr.PostJsonAsync($"{Root}/datasets/payroll/query", query)).GetProperty("rows")[0];
        Assert.Equal(12_000_099, row.GetProperty("total").GetDecimal());
        Assert.Equal("2031-05-01", row.GetProperty("month").GetString());
        var mine = await employee.PostAsJsonAsync($"{Root}/datasets/payroll/query", query);
        Assert.True(mine.StatusCode == HttpStatusCode.NotFound || (await mine.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rows")[0].GetProperty("total").GetDecimal() == 12_000_000);

        foreach (var set in (await hr.GetFromJsonAsync<JsonElement>($"{Root}/datasets")).GetProperty("datasets").EnumerateArray())
        {
            await hr.PostJsonAsync($"{Root}/datasets/{set.GetProperty("code").GetString()}/query", new { limit = 5 });
        }

        var bad = await hr.PostAsJsonAsync($"{Root}/datasets/payroll/query", new { select = new[] { "gross\"; DROP TABLE x" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Dong_bo_nhan_vien_gui_dung_trang_thai_va_khong_gui_email_ca_nhan()
    {
        var company = await api.CompanyAsync();
        var today = DateTime.UtcNow.Date;
        var (gone, _) = await api.EmployeeAsync(company, configure: e => (e.ResignationDate, e.Email) = (DateTime.SpecifyKind(today.AddDays(-3), DateTimeKind.Utc), "ca-nhan@gmail.com"));
        var (leaving, _) = await api.EmployeeAsync(company, configure: e => e.ResignationDate = DateTime.SpecifyKind(today.AddDays(30), DateTimeKind.Utc));
        await using var scope = App.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<CoreDirectoryService>().SyncAsync(null, default) >= 2);
        var calls = _core.Calls.Where(c => c.Path == "/api/directory/sync").Select(c => c.Body).ToList();
        Assert.True(calls[^1].GetProperty("last").GetBoolean());
        Assert.True(calls[0].GetProperty("full").GetBoolean());
        var rows = calls.SelectMany(c => c.GetProperty("employees").EnumerateArray()).ToDictionary(e => e.GetProperty("externalId").GetString()!);
        Assert.Equal("TERMINATED", rows[gone.ToString()].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, rows[gone.ToString()].GetProperty("email").ValueKind);
        Assert.Equal("WORKING", rows[leaving.ToString()].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Khai_bao_va_chuyen_thong_bao_mot_lan()
    {
        var username = await api.CreateAccountAsync();
        var id = await LinkAsync(username);
        await api.WithDbAsync(async db =>
        {
            var user = await db.UserEntities.SingleAsync(u => u.Username == username);
            db.Add(new NotificationEntity { UserId = user.Id, Title = "Đơn mới", Content = "x", Type = NotificationType.Leave, Severity = NotificationSeverity.Info, TargetType = "LEAVE_REQUEST" });
            return await db.SaveChangesAsync();
        });
        await using var scope = App.Services.CreateAsyncScope();
        var link = scope.ServiceProvider.GetRequiredService<CoreLinkService>();
        await link.DeclareAsync(default);
        var declared = _core.Calls.Single(c => c.Path == "/api/module/declare").Body;
        Assert.All(declared.GetProperty("events").EnumerateArray(), e => Assert.StartsWith("hrm.", e.GetProperty("code").GetString()));
        await link.SendNotificationsAsync(default);
        await link.SendNotificationsAsync(default);
        var notice = _core.Calls.Single(c => c.Path == "/api/module/notify" && c.Body.GetProperty("recipients")[0].GetString() == id).Body;
        Assert.Equal("APPROVAL", notice.GetProperty("category").GetString());
    }

    [Fact]
    public async Task Yeu_cau_du_lieu_ca_nhan_an_danh_ung_vien_va_giu_ho_so_lao_dong()
    {
        var company = await api.CompanyAsync();
        var email = $"{Guid.NewGuid():N}@gmail.com";
        await api.EmployeeAsync(company, configure: e => e.Email = email);
        var candidate = await api.WithDbAsync(async db =>
        {
            CandidateEntity c = new() { Code = People.Code("UV"), FullName = "Lê Ứng Viên", Email = email, Phone = "0901 234 567", CvUrl = "https://tep/cv.pdf" };
            db.Add(c);
            await db.SaveChangesAsync();
            return c.Id;
        });
        var core = As();
        var items = (await core.PostJsonAsync($"{Root}/privacy/find", new { email })).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        Assert.Single((await core.PostJsonAsync($"{Root}/privacy/find", new { phone = "+84901234567" })).GetProperty("items").EnumerateArray(), i => i.GetProperty("recordId").GetString() == candidate.ToString());
        var records = items.Select(i => new { category = i.GetProperty("category").GetString(), recordId = i.GetProperty("recordId").GetString() });
        var results = (await core.PostJsonAsync($"{Root}/privacy/execute", new { requestId = "YC-1", action = "ERASE", records })).GetProperty("results").EnumerateArray()
            .ToDictionary(r => r.GetProperty("recordId").GetString()!, r => r.GetProperty("ok").GetBoolean());
        Assert.True(results[candidate.ToString()]);
        Assert.Single(results.Values, ok => !ok);
        var left = await api.WithDbAsync(db => db.CandidateEntities.AsNoTracking().SingleAsync(c => c.Id == candidate));
        Assert.Equal((null, null, null), (left.Email, left.Phone, left.CvUrl));
    }

    [Fact]
    public async Task Truong_tuy_chinh_kiem_tra_gia_tri_va_giu_cot_cu()
    {
        _core.CustomFields.Add(new { code = "size", label = "Cỡ áo", type = "select", required = true, options = new[] { "M", "L" }, isActive = true });
        await using var scope = App.Services.CreateAsyncScope();
        var fields = scope.ServiceProvider.GetRequiredService<CustomFieldService>();
        Dictionary<string, JsonElement> Values(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        Assert.Equal("{\"cu\":1,\"size\":\"L\"}", await fields.ApplyAsync("employee", Values("""{"size":"L","la":"x"}"""), "{\"cu\":1}", default));
        await Assert.ThrowsAsync<HrmApi.Application.Common.Exceptions.AppException>(() => fields.ApplyAsync("employee", Values("""{"size":"XXL"}"""), null, default));
        Assert.Equal("{}", await fields.ApplyAsync("employee", null, "{}", default));
    }
}
