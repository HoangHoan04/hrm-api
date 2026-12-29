namespace HrmApi.Application.Common.Exceptions;

/// <summary>
/// Yêu cầu vi phạm quy tắc nghiệp vụ. API trả 400 kèm nguyên văn thông điệp, nên thông điệp phải đọc được với người dùng.
/// Kế thừa InvalidOperationException để các đoạn đang bắt kiểu đó vẫn chạy đúng.
/// </summary>
public class BusinessException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>Lỗi có mã HTTP riêng (đăng nhập, phiên, khóa API). API trả { message }.</summary>
public sealed class AppException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    public static AppException BadRequest(string message) => new(400, message);
    public static AppException Unauthorized(string message) => new(401, message);
    public static AppException Forbidden(string message) => new(403, message);
    public static AppException NotFound(string message) => new(404, message);
    public static AppException Locked(string message) => new(423, message);
}
