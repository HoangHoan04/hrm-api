using HrmApi.Application.Features.Auth;
using HrmApi.Application.Features.Core;
using HrmApi.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers;

/// <summary>Đăng nhập một lần qua Core Platform.</summary>
[ApiController]
[Route("api/v1/auth/core")]
[Route("api/auth/core")]
[AllowAnonymous]
public class CoreLoginController(CoreLoginService login) : ControllerBase
{
    private const string BrowserCookie = "hrm_core_login";

    [HttpGet("info")]
    public CoreInfoDto Info() => login.GetInfo();

    [HttpGet("start")]
    public async Task<IActionResult> Start([FromQuery] string? returnUrl, CancellationToken ct)
    {
        var (url, browser) = await login.StartAsync(returnUrl, ct);
        Response.Cookies.Append(BrowserCookie, browser, CookieOptions());
        return Redirect(url);
    }

    [HttpGet("callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error, CancellationToken ct) =>
        Redirect(await login.FinishAsync(code, state, error, Request.Cookies[BrowserCookie], ct));

    /// <summary>Đổi vé một lần lấy phiên của HRM; phải đúng trình duyệt đã bắt đầu đăng nhập.</summary>
    [HttpPost("ticket")]
    public async Task<AuthResultDto> Redeem([FromBody] CoreTicketRequest request, CancellationToken ct)
    {
        var session = await login.RedeemAsync(request.Ticket, Request.Cookies[BrowserCookie], new DeviceInfo(request.DeviceId, request.DeviceName, request.Platform), ct);
        Response.Cookies.Delete(BrowserCookie, CookieOptions());
        return session;
    }

    private CookieOptions CookieOptions() => new()
    {
        HttpOnly = true,
        Secure = Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        // Địa chỉ quay về và địa chỉ đổi vé có thể khác nhau ở phần /v1
        Path = "/api",
        MaxAge = CoreLoginService.LoginLifetime,
    };
}

/// <summary>Phần Core gọi sang HRM theo giao ước nối phân hệ, phiên bản 1.</summary>
[ApiController]
[Route("api/core/v1")]
[Route("api/v1/core/v1")]
[AllowAnonymous]
[CoreErrors]
public class CoreModuleController(
    CoreApprovalService approvals, CoreModuleService module, CoreUserService users, CoreDatasetService datasets, CorePrivacyService privacy) : ControllerBase
{
    [HttpGet("manifest")]
    [CoreCall(CoreCallAttribute.Service)]
    public object Manifest() => new
    {
        module = "HRM",
        contract = 1,
        version = CoreLinkService.Version,
        features = new[] { "users", "logout", "approvals", "metrics", "search", "datasets", "privacy" },
    };

    [HttpPost("users/sync")]
    [CoreCall(CoreCallAttribute.Service)]
    public Task<CoreUserSyncResult> SyncUsers([FromBody] CoreUserSyncRequest request, CancellationToken ct) => users.SyncAsync(request, ct);

    [HttpPost("logout")]
    [CoreCall(CoreCallAttribute.Service)]
    public async Task<object> Logout([FromBody] CoreLogoutRequest request, CancellationToken ct)
    {
        await users.LogoutAsync(request, ct);
        return new { ok = true };
    }

    [HttpGet("approvals")]
    [CoreCall(CoreCallAttribute.User)]
    public Task<CoreApprovalList> Approvals([FromQuery] string? view, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
        => approvals.GetAsync(view, page, pageSize, ct);

    [HttpPost("approvals/{id}/decide")]
    [CoreCall(CoreCallAttribute.User)]
    public async Task<object> Decide(string id, [FromBody] CoreDecideRequest request, CancellationToken ct)
    {
        await approvals.DecideAsync(id, request, ct);
        return new { ok = true };
    }

    [HttpGet("metrics")]
    [CoreCall(CoreCallAttribute.User)]
    public Task<CoreMetricList> Metrics([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) => module.GetMetricsAsync(from, to, ct);

    [HttpGet("search")]
    [CoreCall(CoreCallAttribute.User)]
    public Task<CoreHitList> Search([FromQuery] string? q, [FromQuery] int limit = 8, CancellationToken ct = default) => module.SearchAsync(q, limit, ct);

    [HttpGet("datasets")]
    [CoreCall(CoreCallAttribute.User)]
    public DatasetList Datasets() => datasets.Get();

    [HttpPost("datasets/{code}/query")]
    [CoreCall(CoreCallAttribute.User)]
    public Task<DatasetResult> Query(string code, [FromBody] DatasetQuery query, CancellationToken ct) => datasets.QueryAsync(code, query, ct);

    [HttpPost("privacy/find")]
    [CoreCall(CoreCallAttribute.Service)]
    public Task<PrivacyItemList> FindPrivacy([FromBody] PrivacyFindRequest request, CancellationToken ct) => privacy.FindAsync(request, ct);

    [HttpPost("privacy/execute")]
    [CoreCall(CoreCallAttribute.Service)]
    public Task<PrivacyResultList> ExecutePrivacy([FromBody] PrivacyExecuteRequest request, CancellationToken ct) => privacy.ExecuteAsync(request, ct);
}

/// <summary>Trường tùy chỉnh quản lý ở Core và danh sách phân hệ để chuyển nhanh.</summary>
[ApiController]
[Authorize]
[Route("api/v1/core-link")]
public class CoreToolsController(CustomFieldService fields, CoreLinkService core) : ControllerBase
{
    [HttpGet("custom-fields")]
    public Task<IReadOnlyList<CustomFieldDto>> CustomFields([FromQuery] string? entity, CancellationToken ct) => fields.GetAsync(entity, ct);

    [HttpGet("apps")]
    public Task<IReadOnlyList<CoreApp>> Apps(CancellationToken ct) => core.GetAppsAsync(ct);
}
