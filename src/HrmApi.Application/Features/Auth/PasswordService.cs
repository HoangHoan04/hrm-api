using System.Net;
using System.Security.Cryptography;
using System.Text;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Permission;
using Microsoft.AspNetCore.Identity;

namespace HrmApi.Application.Features.Auth;

/// <summary>Đổi mật khẩu và quên mật khẩu bằng mã OTP qua email.</summary>
public sealed class PasswordService(IApplicationDbContext context, AuthUserStore users, IPasswordHasher<UserEntity> hasher, IEmailService email)
{
    private const int MaxOtpAttempts = 5;
    private const string InvalidOtp = "Mã xác thực không hợp lệ hoặc đã hết hạn.";
    private const string GenericSent = "Nếu email tồn tại trong hệ thống, mã xác thực đã được gửi. Vui lòng kiểm tra hộp thư.";
    private static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan OtpResendCooldown = TimeSpan.FromSeconds(60);

    public async Task<AuthMessageDto> ChangeAsync(ChangePasswordRequest request, CancellationToken ct)
    {
        UserEntity user = await users.GetCurrentAsync(ct);
        string current = !string.IsNullOrEmpty(request.CurrentPassword) ? request.CurrentPassword : request.OldPassword ?? string.Empty;
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, current) == PasswordVerificationResult.Failed)
        {
            throw AppException.BadRequest("Mật khẩu hiện tại không chính xác.");
        }

        ValidateNew(request.NewPassword, request.ConfirmNewPassword);
        if (request.NewPassword == current)
        {
            throw AppException.BadRequest("Mật khẩu mới phải khác mật khẩu hiện tại.");
        }

        SetPassword(user, request.NewPassword);
        _ = await context.SaveChangesAsync(ct);
        return new AuthMessageDto("Đổi mật khẩu thành công.");
    }

    /// <summary>Luôn trả cùng một thông điệp để không lộ email có tồn tại hay không.</summary>
    public async Task<AuthMessageDto> SendOtpAsync(ForgotPasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            throw AppException.BadRequest("Vui lòng nhập email.");
        }

        AuthMessageDto result = new(GenericSent, (int)OtpLifetime.TotalSeconds);
        UserEntity? user = await users.FindByLoginAsync(request.Email, ct);
        DateTime now = DateTime.UtcNow;
        if (user is not { IsActive: true } || user.ResetPasswordOtpExpiresAt - OtpLifetime + OtpResendCooldown > now)
        {
            return result;
        }

        string otp = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        user.ResetPasswordOtp = $"{HashOtp(user.Id, otp)}|0";
        user.ResetPasswordOtpExpiresAt = now.Add(OtpLifetime);
        _ = await context.SaveChangesAsync(ct);

        string? to = AuthUserStore.FirstNonEmpty(user.Employee?.CompanyEmail, user.Email, user.Username.Contains('@') ? user.Username : null);
        if (to != null)
        {
            await email.SendEmailAsync(
                to,
                "[HRM] Mã xác thực đặt lại mật khẩu",
                $"""
                <p>Xin chào <b>{WebUtility.HtmlEncode(user.Username)}</b>,</p>
                <p>Mã xác thực đặt lại mật khẩu của bạn là:</p>
                <p style="font-size:24px;font-weight:bold;letter-spacing:6px">{otp}</p>
                <p>Mã có hiệu lực trong {(int)OtpLifetime.TotalMinutes} phút. Nếu bạn không yêu cầu, hãy bỏ qua email này.</p>
                """);
        }

        return result;
    }

    /// <summary>Kiểm tra OTP mà không tiêu thụ, dùng cho bước 2 của màn quên mật khẩu.</summary>
    public Task VerifyOtpAsync(VerifyResetOtpRequest request, CancellationToken ct) => FindByOtpAsync(request, ct);

    public async Task<AuthMessageDto> ResetAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        ValidateNew(request.NewPassword, request.ConfirmNewPassword);
        UserEntity user = await FindByOtpAsync(request, ct);
        SetPassword(user, request.NewPassword);
        user.ResetPasswordOtp = null;
        user.ResetPasswordOtpExpiresAt = null;
        user.FailedLoginAttempts = 0;
        user.IsLocked = false;
        user.LockedUntil = null;
        await users.RevokeAllSessionsAsync(user.Id, "Password reset", ct);
        _ = await context.SaveChangesAsync(ct);
        return new AuthMessageDto("Đặt lại mật khẩu thành công. Vui lòng đăng nhập lại.");
    }

    private void SetPassword(UserEntity user, string password)
    {
        user.PasswordHash = hasher.HashPassword(user, password);
        user.MustChangePassword = false;
        user.PasswordChangedAt = DateTime.UtcNow;
    }

    /// <summary>ResetPasswordOtp lưu dạng "{hash}|{số lần nhập sai}". Sai quá số lần cho phép thì mã bị hủy.</summary>
    private async Task<UserEntity> FindByOtpAsync(VerifyResetOtpRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Otp))
        {
            throw AppException.BadRequest("Vui lòng nhập email và mã xác thực.");
        }

        UserEntity? user = await users.FindByLoginAsync(request.Email, ct);
        if (user is not { IsActive: true } || string.IsNullOrEmpty(user.ResetPasswordOtp)
            || user.ResetPasswordOtpExpiresAt == null || user.ResetPasswordOtpExpiresAt < DateTime.UtcNow)
        {
            throw AppException.BadRequest(InvalidOtp);
        }

        string[] parts = user.ResetPasswordOtp.Split('|');
        int attempts = parts.Length > 1 && int.TryParse(parts[1], out int parsed) ? parsed : 0;
        if (CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(parts[0]), Encoding.ASCII.GetBytes(HashOtp(user.Id, request.Otp.Trim()))))
        {
            return user;
        }

        attempts++;
        bool exhausted = attempts >= MaxOtpAttempts;
        user.ResetPasswordOtp = exhausted ? null : $"{parts[0]}|{attempts}";
        user.ResetPasswordOtpExpiresAt = exhausted ? null : user.ResetPasswordOtpExpiresAt;
        _ = await context.SaveChangesAsync(ct);
        throw AppException.BadRequest(exhausted ? "Nhập sai mã quá nhiều lần. Vui lòng yêu cầu mã mới." : InvalidOtp);
    }

    private static string HashOtp(Guid userId, string otp) => AuthUserStore.Hash($"{userId:N}:{otp}");

    private static void ValidateNew(string? password, string? confirm)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
        {
            throw AppException.BadRequest("Mật khẩu mới phải có ít nhất 6 ký tự.");
        }

        if (confirm != null && confirm != password)
        {
            throw AppException.BadRequest("Mật khẩu xác nhận không khớp.");
        }
    }
}
