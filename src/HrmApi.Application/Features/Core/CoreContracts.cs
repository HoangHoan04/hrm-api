using System.Security.Claims;
using System.Text.Json;

namespace HrmApi.Application.Features.Core;

/// <summary>Cấu hình nối với Core Platform (khóa <c>Core:*</c>). Thiếu một trong ba giá trị đầu thì HRM chạy riêng như cũ.</summary>
/// <param name="Url">Địa chỉ công khai, cũng là bên phát hành token.</param>
/// <param name="InternalUrl">Địa chỉ máy chủ gọi nội bộ, để trống thì dùng <paramref name="Url"/>.</param>
/// <param name="WebUrl">Trang quản trị HRM, nơi quay về sau khi đăng nhập.</param>
public sealed record CoreOptions(
    string? Url = null, string? InternalUrl = null, string? ClientId = null, string? ClientSecret = null, string? RedirectUri = null, string? WebUrl = null)
{
    public bool Enabled => !string.IsNullOrWhiteSpace(Url) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    public string Issuer => Url!.TrimEnd('/');

    public string Server => (string.IsNullOrWhiteSpace(InternalUrl) ? Url! : InternalUrl).TrimEnd('/');
}

/// <summary>Gọi máy chủ Core và kiểm tra token do Core ký.</summary>
public interface ICoreClient
{
    /// <summary>Đổi mã đăng nhập lấy <c>id_token</c> đã kiểm tra chữ ký, bên phát hành, bên nhận, hạn và <paramref name="nonce"/>.</summary>
    Task<ClaimsPrincipal> ExchangeCodeAsync(string code, string codeVerifier, string nonce, CancellationToken ct);

    /// <summary>Kiểm tra token khi Core gọi sang; null là không hợp lệ.</summary>
    Task<ClaimsPrincipal?> VerifyModuleCallAsync(string token, CancellationToken ct);

    /// <summary>Gọi API của Core bằng token máy. Lỗi mạng hoặc lỗi của Core thành <see cref="CoreUnavailableException"/>.</summary>
    Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct);
}

/// <summary>Core không trả lời hoặc từ chối; việc của HRM vẫn chạy tiếp.</summary>
public sealed class CoreUnavailableException(string message, int? status = null) : Exception(message)
{
    public int? Status { get; } = status;
}
