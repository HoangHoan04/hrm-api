using System.Security.Cryptography;
using System.Text;
using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Permission;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Auth;

/// <summary>Truy vấn và quy tắc dùng chung của các dịch vụ đăng nhập.</summary>
public sealed class AuthUserStore(IApplicationDbContext context, IAuthContextService authContext, ICurrentUserService currentUser)
{
    private const int MaxFailedLoginAttempts = 5;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Tìm theo tên đăng nhập, email tài khoản hoặc email công ty của nhân viên.
    /// Email cá nhân của nhân viên KHÔNG được dùng để đăng nhập.
    /// </summary>
    public Task<UserEntity?> FindByLoginAsync(string login, CancellationToken ct)
    {
        login = login.Trim().ToLowerInvariant();
        return context.UserEntities
            .Include(u => u.Employee)
            .Where(u => !u.IsDeleted)
            .FirstOrDefaultAsync(u =>
                u.Username.ToLower() == login
                || (u.Email != null && u.Email.ToLower() == login)
                || (u.Employee != null && u.Employee.CompanyEmail != null && u.Employee.CompanyEmail.ToLower() == login), ct);
    }

    public async Task<UserEntity> GetCurrentAsync(CancellationToken ct) =>
        await context.UserEntities
            .Include(u => u.Employee)
            .FirstOrDefaultAsync(u => u.Id == currentUser.UserId && !u.IsDeleted && u.IsActive, ct)
        ?? throw AppException.Unauthorized("Tài khoản không tồn tại hoặc đã bị khóa.");

    public async Task<(List<string> Roles, List<string> Permissions)> LoadAccessAsync(UserEntity user, CancellationToken ct)
    {
        var access = await authContext.LoadAuthContextAsync(user.Id, ct);
        List<string> roles = [.. access.Roles];
        if (user.Type == UserType.Admin && !roles.Contains(RoleCodes.Admin))
        {
            roles.Insert(0, RoleCodes.Admin);
        }

        if (roles.Count == 0)
        {
            roles.Add(user.Type ?? RoleCodes.Employee);
        }

        return (roles, [.. access.Permissions]);
    }

    /// <summary>Chặn tài khoản ngừng hoạt động hoặc đang bị khóa tạm.</summary>
    public static void EnsureCanSignIn(UserEntity user)
    {
        if (!user.IsActive || user.IsDeleted)
        {
            throw AppException.Forbidden("Tài khoản đã bị vô hiệu hóa. Vui lòng liên hệ quản trị viên.");
        }

        if (user.IsLocked && user.LockedUntil > DateTime.UtcNow)
        {
            double minutes = Math.Ceiling((user.LockedUntil.Value - DateTime.UtcNow).TotalMinutes);
            throw AppException.Locked($"Tài khoản tạm thời bị khóa do nhiều lần đăng nhập thất bại. Vui lòng thử lại sau {minutes} phút.");
        }
    }

    public async Task RegisterFailureAsync(UserEntity user, CancellationToken ct)
    {
        user.FailedLoginAttempts++;
        if (user.FailedLoginAttempts >= MaxFailedLoginAttempts)
        {
            user.IsLocked = true;
            user.LockedUntil = DateTime.UtcNow.Add(LockDuration);
            user.FailedLoginAttempts = 0;
        }

        _ = await context.SaveChangesAsync(ct);
    }

    public async Task RevokeAllSessionsAsync(Guid userId, string reason, CancellationToken ct)
    {
        DateTime now = DateTime.UtcNow;
        foreach (UserTokenEntity token in await context.UserTokenEntities.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct))
        {
            token.RevokedAt = now;
            token.RevokedReason = reason;
        }
    }

    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)).Replace("+", "-").Replace("/", "_").Replace("=", "");

    public static string Hash(string value) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
