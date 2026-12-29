using HrmApi.Application.Common.Exceptions;
using Microsoft.AspNetCore.Diagnostics;

namespace HrmApi.WebApi.Middleware;

/// <summary>
/// Nơi duy nhất đổi lỗi thành phản hồi HTTP. Lỗi nghiệp vụ trả chuỗi văn bản như trước để trang quản trị và ứng dụng
/// di động không phải sửa; lỗi ngoài dự kiến chỉ ghi vào log, không lộ chi tiết ra ngoài.
/// </summary>
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        switch (exception)
        {
            case BusinessException business:
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync(business.Message, cancellationToken);
                return true;
            case AppException app:
                context.Response.StatusCode = app.StatusCode;
                await context.Response.WriteAsJsonAsync(new { message = app.Message }, cancellationToken);
                return true;
            case BadHttpRequestException bad:
                context.Response.StatusCode = bad.StatusCode;
                await context.Response.WriteAsJsonAsync(new { message = "Yêu cầu không hợp lệ." }, cancellationToken);
                return true;
            case OperationCanceledException when context.RequestAborted.IsCancellationRequested:
                context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
                return true;
            default:
                logger.LogError(exception, "Unhandled exception at {Path}", context.Request.Path);
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await context.Response.WriteAsJsonAsync(new { message = "Hệ thống gặp lỗi, vui lòng thử lại sau." }, cancellationToken);
                return true;
        }
    }
}
