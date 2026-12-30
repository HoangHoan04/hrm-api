using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Permission;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Auth;

/// <summary>Đăng nhập, làm mới, đăng xuất và quản lý phiên.</summary>
public sealed class SessionService(
    IApplicationDbContext context,
    AuthUserStore users,
    IPasswordHasher<UserEntity> hasher,
    IAccessTokenService tokens,
    ICurrentUserService currentUser)
{
    private const string BadCredentials = "Email công ty hoặc mật khẩu không chính xác.";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(7);

    /// <returns>AuthResultDto, hoặc TwoFactorRequiredDto khi cần mã xác thực.</returns>
    public async Task<object> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        string? login = AuthUserStore.FirstNonEmpty(request.Username, request.Email);
        if (login == null || string.IsNullOrWhiteSpace(request.Password))
        {
            throw AppException.BadRequest("Vui lòng nhập email công ty và mật khẩu.");
        }

        UserEntity user = await users.FindByLoginAsync(login, ct) ?? throw AppException.Unauthorized(BadCredentials);
        AuthUserStore.EnsureCanSignIn(user);

        PasswordVerificationResult verified = hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verified == PasswordVerificationResult.Failed)
        {
            await users.RegisterFailureAsync(user, ct);
            throw AppException.Unauthorized(BadCredentials);
        }

        if (verified == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, request.Password);
        }

        if (RequiresTwoFactor(user))
        {
            if (string.IsNullOrWhiteSpace(request.Code2fa))
            {
                return new TwoFactorRequiredDto(user.Username);
            }

            await VerifyTwoFactorAsync(user, request.Code2fa, ct);
        }

        return await SignInAsync(user, new DeviceInfo(request.DeviceId, request.DeviceName, request.Platform), ct);
    }

    public static bool RequiresTwoFactor(UserEntity user) => user.TwoFactorEnabled && !string.IsNullOrWhiteSpace(user.TwoFactorSecret);

    public async Task VerifyTwoFactorAsync(UserEntity user, string code, CancellationToken ct)
    {
        if (!TotpHelper.VerifyCode(user.TwoFactorSecret ?? string.Empty, code))
        {
            await users.RegisterFailureAsync(user, ct);
            throw AppException.Unauthorized("Mã xác thực 2 bước không chính xác hoặc đã hết hạn.");
        }
    }

    /// <summary>Mở phiên mới cho tài khoản đã xác thực xong.</summary>
    public async Task<AuthResultDto> SignInAsync(UserEntity user, DeviceInfo device, CancellationToken ct, string? coreSessionId = null)
    {
        user.FailedLoginAttempts = 0;
        user.IsLocked = false;
        user.LockedUntil = null;
        user.LastLoginAt = DateTime.UtcNow;
        user.LastLoginIp = currentUser.IpAddress;

        string refreshToken = AuthUserStore.NewToken();
        UserTokenEntity session = AddSession(user.Id, refreshToken, device, coreSessionId);
        AuthResultDto result = await BuildResultAsync(user, session.Id, refreshToken, ct);
        _ = await context.SaveChangesAsync(ct);
        return result;
    }

    public async Task<AuthResultDto> RefreshAsync(RefreshRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            throw AppException.BadRequest("Refresh token không hợp lệ.");
        }

        string hash = AuthUserStore.Hash(request.RefreshToken.Trim());
        UserTokenEntity? stored = await context.UserTokenEntities
            .Include(t => t.User).ThenInclude(u => u.Employee)
            .FirstOrDefaultAsync(t => t.RefreshTokenHash == hash, ct);
        if (stored == null || stored.RevokedAt != null || stored.ExpiresAt < DateTime.UtcNow)
        {
            throw AppException.Unauthorized("Phiên làm việc đã hết hạn. Vui lòng đăng nhập lại.");
        }

        UserEntity user = stored.User;
        if (!user.IsActive || user.IsDeleted || (user.IsLocked && user.LockedUntil > DateTime.UtcNow))
        {
            throw AppException.Unauthorized("Tài khoản không hợp lệ hoặc đã bị khóa.");
        }

        string refreshToken = AuthUserStore.NewToken();
        UserTokenEntity next = AddSession(user.Id, refreshToken, new DeviceInfo(stored.DeviceId, stored.DeviceName, stored.Platform), stored.CoreSessionId);
        AuthResultDto result = await BuildResultAsync(user, next.Id, refreshToken, ct);

        // Lưu token mới trước rồi mới trỏ ReplacedByTokenId, vì cột này là khóa ngoại về chính bảng
        _ = await context.SaveChangesAsync(ct);
        stored.RevokedAt = DateTime.UtcNow;
        stored.RevokedReason = "Replaced by new token";
        stored.ReplacedByTokenId = next.Id;
        _ = await context.SaveChangesAsync(ct);
        return result;
    }

    public async Task LogoutAsync(LogoutRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return;
        }

        string hash = AuthUserStore.Hash(request.RefreshToken.Trim());
        UserTokenEntity? token = await context.UserTokenEntities.FirstOrDefaultAsync(t => t.RefreshTokenHash == hash && t.RevokedAt == null, ct);
        if (token != null)
        {
            token.RevokedAt = DateTime.UtcNow;
            token.RevokedReason = "User logged out";
            _ = await context.SaveChangesAsync(ct);
        }
    }

    public async Task<List<SessionDto>> ListAsync(bool includeRevoked, CancellationToken ct)
    {
        Guid? sessionId = currentUser.SessionId;
        DateTime now = DateTime.UtcNow;
        return await context.UserTokenEntities.AsNoTracking()
            .Where(t => t.UserId == currentUser.UserId && (includeRevoked || (t.RevokedAt == null && t.ExpiresAt > now)))
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new SessionDto(t.Id, t.DeviceName, t.Platform, t.IpAddress, t.CreatedAt, t.ExpiresAt, t.RevokedAt, t.Id == sessionId))
            .ToListAsync(ct);
    }

    public async Task RevokeAsync(Guid id, CancellationToken ct)
    {
        UserTokenEntity? session = await context.UserTokenEntities
            .FirstOrDefaultAsync(t => t.Id == id && t.UserId == currentUser.UserId && t.RevokedAt == null, ct);
        if (session != null)
        {
            session.RevokedAt = DateTime.UtcNow;
            session.RevokedReason = "Revoked by user";
            _ = await context.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Token truy cập còn dùng được không: tài khoản đang hoạt động và phiên chưa bị hủy. Phiên đã làm mới thì xét phiên thay thế nó.
    /// </summary>
    public static async Task<bool> IsAliveAsync(IApplicationDbContext context, Guid userId, Guid sessionId, CancellationToken ct)
    {
        for (int hop = 0; hop < 20; hop++)
        {
            var session = await context.UserTokenEntities.AsNoTracking()
                .Where(t => t.Id == sessionId && t.UserId == userId && t.User.IsActive && !t.User.IsDeleted)
                .Select(t => new { t.RevokedAt, t.ReplacedByTokenId })
                .FirstOrDefaultAsync(ct);
            if (session == null || session.RevokedAt == null)
            {
                return session != null;
            }

            if (session.ReplacedByTokenId is not { } next)
            {
                return false;
            }

            sessionId = next;
        }

        return false;
    }

    private UserTokenEntity AddSession(Guid userId, string refreshToken, DeviceInfo device, string? coreSessionId)
    {
        UserTokenEntity session = new()
        {
            UserId = userId,
            RefreshTokenHash = AuthUserStore.Hash(refreshToken),
            DeviceId = device.DeviceId,
            CoreSessionId = coreSessionId,
            DeviceName = AuthUserStore.FirstNonEmpty(device.DeviceName, currentUser.UserAgent),
            Platform = AuthUserStore.FirstNonEmpty(device.Platform) ?? "Web",
            IpAddress = currentUser.IpAddress,
            UserAgent = currentUser.UserAgent,
            ExpiresAt = DateTime.UtcNow.Add(SessionLifetime),
        };
        _ = context.UserTokenEntities.Add(session);
        return session;
    }

    private async Task<AuthResultDto> BuildResultAsync(UserEntity user, Guid sessionId, string refreshToken, CancellationToken ct)
    {
        (List<string> roles, List<string> permissions) = await users.LoadAccessAsync(user, ct);
        (string accessToken, int minutes) = tokens.Create(user, sessionId, roles, permissions);
        string fullName = user.Employee != null ? $"{user.Employee.LastName} {user.Employee.FirstName}".Trim() : user.Username;
        AuthUserDto dto = new(
            user.Id, user.Username, user.Email ?? "", fullName, roles.FirstOrDefault() ?? RoleCodes.Employee, user.Type,
            user.EmployeeId, user.CompanyId, user.BranchId, user.MustChangePassword);
        return new AuthResultDto(accessToken, refreshToken, minutes * 60, dto, roles, permissions);
    }
}
