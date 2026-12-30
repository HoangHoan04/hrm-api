using System.Security.Claims;
using HrmApi.Application.Common.Exceptions;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Features.Auth;
using HrmApi.Application.Features.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.WebApi.Authorization;

/// <summary>
/// Đường dẫn chỉ Core được gọi. Kiểm tra token do Core ký; <c>user</c> thì chạy với quyền của đúng người đang dùng Core.
/// Đặt cùng <c>[AllowAnonymous]</c> vì đây không phải token đăng nhập của HRM.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CoreCallAttribute(string act) : Attribute, IAsyncAuthorizationFilter
{
    public const string User = "user";
    public const string Service = "service";

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        var services = http.RequestServices;
        if (!services.GetRequiredService<CoreOptions>().Enabled)
        {
            context.Result = CoreErrors.Result(404, "NOT_FOUND", "Chưa nối với Core Platform.");
            return;
        }

        // Bỏ danh tính đọc từ token thường, chỉ tin token vừa kiểm tra ở đây
        http.User = new ClaimsPrincipal(new ClaimsIdentity());
        var header = http.Request.Headers.Authorization.ToString();
        ClaimsPrincipal? caller;
        try
        {
            caller = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? await services.GetRequiredService<ICoreClient>().VerifyModuleCallAsync(header["Bearer ".Length..].Trim(), http.RequestAborted) : null;
        }
        catch (CoreUnavailableException)
        {
            context.Result = CoreErrors.Result(503, "CORE_UNAVAILABLE", "Chưa đọc được khóa của Core để kiểm tra.");
            return;
        }

        if (caller?.FindFirst("act")?.Value != act)
        {
            context.Result = CoreErrors.Result(401, "AUTH_UNAUTHORIZED", "Token không hợp lệ.");
            return;
        }

        if (act == Service)
        {
            return;
        }

        var coreUserId = caller.FindFirst("sub")?.Value;
        var user = string.IsNullOrEmpty(coreUserId) ? null : await services.GetRequiredService<IApplicationDbContext>().UserEntities.AsNoTracking()
            .FirstOrDefaultAsync(u => u.CoreUserId == coreUserId && u.IsActive && !u.IsDeleted, http.RequestAborted);
        if (user is null)
        {
            context.Result = CoreErrors.Result(403, "NO_ACCOUNT", "Tài khoản này chưa được vào phân hệ Nhân sự.");
            return;
        }

        var (roles, permissions) = await services.GetRequiredService<AuthUserStore>().LoadAccessAsync(user, http.RequestAborted);
        http.User = services.GetRequiredService<IAccessTokenService>().CreatePrincipal(user, roles, permissions);
    }
}

/// <summary>Lỗi trả cho Core có mã và câu tiếng Việt, khác lỗi dạng văn bản mà web và ứng dụng di động đang đọc.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class CoreErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        context.Result = context.Exception switch
        {
            AlreadyDecidedException e => CoreErrors.Result(409, "ALREADY_DECIDED", e.Message),
            BusinessException e => CoreErrors.Result(400, "INVALID", e.Message),
            AppException e => CoreErrors.Result(e.StatusCode, e.StatusCode switch { 400 => "INVALID", 403 => "FORBIDDEN", 404 => "NOT_FOUND", _ => "ERROR" }, e.Message),
            _ => null,
        };
    }
}

internal static class CoreErrors
{
    public static ObjectResult Result(int status, string code, string message) => new(new { code, message }) { StatusCode = status };
}
