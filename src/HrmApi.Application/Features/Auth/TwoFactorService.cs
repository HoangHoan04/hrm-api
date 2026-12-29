using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Permission;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;

namespace HrmApi.Application.Features.Auth;

/// <summary>Xác thực hai bước bằng ứng dụng tạo mã (TOTP).</summary>
public sealed class TwoFactorService(
    IApplicationDbContext context, AuthUserStore users, IPasswordHasher<UserEntity> hasher, IConfiguration configuration)
{
    /// <summary>Sinh khóa mới, chưa bật. Người dùng quét QR rồi gọi EnableAsync với mã 6 số.</summary>
    public async Task<TwoFactorSetupDto> SetupAsync(CancellationToken ct)
    {
        UserEntity user = await users.GetCurrentAsync(ct);
        if (user.TwoFactorEnabled)
        {
            throw AppException.BadRequest("Xác thực 2 bước đã được bật. Hãy tắt trước khi thiết lập lại.");
        }

        user.TwoFactorSecret = TotpHelper.GenerateSecret();
        _ = await context.SaveChangesAsync(ct);
        return new TwoFactorSetupDto(
            user.TwoFactorSecret,
            TotpHelper.BuildOtpAuthUri(user.TwoFactorSecret, user.Email ?? user.Username, configuration["AuthSettings:TotpIssuer"] ?? "THOHO HRM"));
    }

    public async Task<AuthMessageDto> EnableAsync(TwoFactorCodeRequest request, CancellationToken ct)
    {
        UserEntity user = await users.GetCurrentAsync(ct);
        if (user.TwoFactorEnabled)
        {
            throw AppException.BadRequest("Xác thực 2 bước đã được bật.");
        }

        if (string.IsNullOrWhiteSpace(user.TwoFactorSecret))
        {
            throw AppException.BadRequest("Chưa thiết lập xác thực 2 bước. Vui lòng tạo mã QR trước.");
        }

        if (!TotpHelper.VerifyCode(user.TwoFactorSecret, request.Code))
        {
            throw AppException.BadRequest("Mã xác thực không chính xác. Kiểm tra lại đồng hồ trên điện thoại và thử lại.");
        }

        user.TwoFactorEnabled = true;
        user.TwoFactorEnabledAt = DateTime.UtcNow;
        _ = await context.SaveChangesAsync(ct);
        return new AuthMessageDto("Đã bật xác thực 2 bước.");
    }

    public async Task<AuthMessageDto> DisableAsync(TwoFactorDisableRequest request, CancellationToken ct)
    {
        UserEntity user = await users.GetCurrentAsync(ct);
        if (!user.TwoFactorEnabled)
        {
            throw AppException.BadRequest("Xác thực 2 bước chưa được bật.");
        }

        if (string.IsNullOrEmpty(request.Password)
            || hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            throw AppException.BadRequest("Mật khẩu không chính xác.");
        }

        if (!TotpHelper.VerifyCode(user.TwoFactorSecret ?? string.Empty, request.Code))
        {
            throw AppException.BadRequest("Mã xác thực không chính xác.");
        }

        user.TwoFactorEnabled = false;
        user.TwoFactorEnabledAt = null;
        user.TwoFactorSecret = null;
        _ = await context.SaveChangesAsync(ct);
        return new AuthMessageDto("Đã tắt xác thực 2 bước.");
    }
}
