namespace HrmApi.Application.Features.Auth;

public class LoginRequest
{
    public string? Username { get; set; }
    public string? Email { get; set; }
    public string Password { get; set; } = string.Empty;
    public string? Code2fa { get; set; }
    public string? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public string? Platform { get; set; }
}

public class RefreshRequest
{
    public string RefreshToken { get; set; } = string.Empty;
}

public class LogoutRequest
{
    public string? RefreshToken { get; set; }
}

public class ChangePasswordRequest
{
    public string? CurrentPassword { get; set; }

    /// <summary>Alias của CurrentPassword (một số màn hình gửi oldPassword).</summary>
    public string? OldPassword { get; set; }
    public string NewPassword { get; set; } = string.Empty;
    public string? ConfirmNewPassword { get; set; }
}

public class ForgotPasswordRequest
{
    public string? Email { get; set; }
}

public class VerifyResetOtpRequest
{
    public string? Email { get; set; }
    public string? Otp { get; set; }
}

public class ResetPasswordRequest : VerifyResetOtpRequest
{
    public string NewPassword { get; set; } = string.Empty;
    public string? ConfirmNewPassword { get; set; }
}

public class TwoFactorCodeRequest
{
    public string Code { get; set; } = string.Empty;
}

public class TwoFactorDisableRequest : TwoFactorCodeRequest
{
    public string? Password { get; set; }
}

public class UpdateProfileRequest
{
    public string Email { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
}

/// <summary>Thiết bị đang đăng nhập, ghi vào phiên.</summary>
public sealed record DeviceInfo(string? DeviceId, string? DeviceName, string? Platform);

public sealed record AuthUserDto(
    Guid Id,
    string Username,
    string Email,
    string FullName,
    string Role,
    string Type,
    Guid? EmployeeId,
    Guid? CompanyId,
    Guid? BranchId,
    bool MustChangePassword);

/// <summary>Kết quả đăng nhập hoặc làm mới phiên.</summary>
public sealed record AuthResultDto(
    string AccessToken,
    string RefreshToken,
    int ExpiresIn,
    AuthUserDto User,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions)
{
    /// <summary>Alias của AccessToken cho các bản ứng dụng cũ.</summary>
    public string Token => AccessToken;
    public bool MustChangePassword => User.MustChangePassword;
}

/// <summary>Mật khẩu đúng nhưng tài khoản bật xác thực hai bước: gọi lại kèm mã. Ticket chỉ có khi đăng nhập Google, Microsoft.</summary>
public sealed record TwoFactorRequiredDto(string Username, string? Ticket = null)
{
    public bool RequiresTwoFactor => true;
}

public sealed record AuthMessageDto(string Message, int? ExpiresInSeconds = null)
{
    public bool Success => true;
}

public sealed record TwoFactorSetupDto(string Secret, string OtpAuthUri);

public sealed record SessionDto(
    Guid Id,
    string? DeviceName,
    string Platform,
    string? IpAddress,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    DateTime? RevokedAt,
    bool IsCurrent);
