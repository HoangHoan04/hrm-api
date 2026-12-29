namespace HrmApi.Application.Common.Interfaces;

/// <summary>Danh tính đã được Google hoặc Microsoft xác nhận. VerifiedEmail chỉ có khi email chắc chắn thuộc về người này.</summary>
public sealed record SsoIdentity(string Subject, string? VerifiedEmail);

public interface ISsoIdentityProvider
{
    bool IsEnabled(string provider);

    Task<string> BuildAuthorizationUrlAsync(string provider, string state, string nonce, string codeVerifier, CancellationToken ct);

    /// <summary>Đổi mã lấy ID token rồi kiểm chữ ký, nơi phát hành, nonce.</summary>
    Task<SsoIdentity> RedeemAsync(string provider, string code, string nonce, string codeVerifier, CancellationToken ct);
}

public static class SsoProvider
{
    public const string Google = "google";
    public const string Microsoft = "microsoft";
}
