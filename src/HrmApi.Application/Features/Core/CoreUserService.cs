using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Features.Auth;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Permission;
using HrmApi.Domain.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Core;

public sealed class CoreUserSyncRequest
{
    public List<CoreUserRow> Users { get; set; } = [];
}

public sealed class CoreUserRow
{
    public string? CoreUserId { get; set; }
    public string? Username { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? EmployeeCode { get; set; }
    public string? Status { get; set; }

    /// <summary>Mã vai trò của HRM; null là không đụng vào vai trò.</summary>
    public List<string>? Roles { get; set; }
}

public sealed record CoreUserResult(string? CoreUserId, bool Ok, string? Warning);

public sealed record CoreUserSyncResult(IReadOnlyList<CoreUserResult> Results);

public sealed class CoreLogoutRequest
{
    public string? CoreUserId { get; set; }
    public string? Sid { get; set; }
}

/// <summary>Nhận tài khoản, vai trò, việc khóa và đăng xuất từ Core. Hồ sơ nhân viên do HRM giữ nên không sửa theo Core.</summary>
public sealed class CoreUserService(IApplicationDbContext db, AuthUserStore store, IPasswordHasher<UserEntity> hasher, IPermissionCache cache)
{
    private const int MaxUsers = 200;
    private const string Active = "ACTIVE";

    /// <summary>Các lần đồng bộ chạy lần lượt để hai lần gọi cùng lúc không tạo trùng tài khoản.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<CoreUserSyncResult> SyncAsync(CoreUserSyncRequest request, CancellationToken ct)
    {
        if (request.Users.Count > MaxUsers)
        {
            throw AppException.BadRequest($"Mỗi lần nhận tối đa {MaxUsers} người.");
        }

        List<CoreUserResult> results = [];
        await Gate.WaitAsync(ct);
        try
        {
            foreach (CoreUserRow row in request.Users)
            {
                try
                {
                    results.Add(await SyncOneAsync(row, ct));
                }
                catch (Exception e) when (e is AppException or DbUpdateException)
                {
                    // Một người lỗi không làm hỏng người khác
                    db.ClearTracked();
                    results.Add(new CoreUserResult(row.CoreUserId, false, e is AppException ? e.Message : "Dữ liệu trùng với tài khoản khác."));
                }
            }
        }
        finally
        {
            _ = Gate.Release();
        }

        return new CoreUserSyncResult(results);
    }

    public async Task LogoutAsync(CoreLogoutRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.CoreUserId))
        {
            throw AppException.BadRequest("Thiếu mã tài khoản Core.");
        }

        _ = await db.UserTokenEntities
            .Where(t => t.RevokedAt == null && t.User.CoreUserId == request.CoreUserId && (request.Sid == null || t.CoreSessionId == request.Sid))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow).SetProperty(t => t.RevokedReason, "CORE_LOGOUT"), ct);
    }

    private async Task<CoreUserResult> SyncOneAsync(CoreUserRow row, CancellationToken ct)
    {
        string coreUserId = row.CoreUserId?.Trim() is { Length: > 0 and <= 100 } id ? id : throw AppException.BadRequest("Mã tài khoản Core không hợp lệ.");
        string status = string.IsNullOrWhiteSpace(row.Status) ? Active : row.Status.Trim().ToUpperInvariant();
        List<string> warnings = [];
        UserEntity? user = await FindAsync(coreUserId, row, ct);
        if (user == null)
        {
            if (status != Active)
            {
                return new CoreUserResult(coreUserId, true, null);
            }

            user = await CreateAsync(row, warnings, ct);
        }

        user.CoreUserId = coreUserId;
        if (user.EmployeeId == null)
        {
            user.Email ??= Clean(row.Email)?.ToLowerInvariant();
            user.PhoneNumber ??= Clean(row.Phone);
        }

        if (status != Active)
        {
            if (user.IsActive && await IsLastAdminAsync(user, ct))
            {
                warnings.Add("Đây là quản trị viên cuối cùng của HRM nên không khóa.");
            }
            else
            {
                user.IsActive = false;
                user.CoreStatus = status;
                await store.RevokeAllSessionsAsync(user.Id, status == "LOCKED" ? "CORE_LOCKED" : "CORE_DISABLED", ct);
            }
        }
        else
        {
            // Chỉ mở lại khi chính Core đã khóa; tài khoản do quản trị viên HRM khóa thì giữ nguyên
            if (!user.IsActive && user.CoreStatus is not (null or Active))
            {
                user.IsActive = true;
            }
            else if (!user.IsActive)
            {
                warnings.Add("Tài khoản đang bị khóa ở HRM.");
            }

            user.CoreStatus = Active;
        }

        user.UpdatedAt = DateTime.UtcNow;
        if (row.Roles != null)
        {
            await SetRolesAsync(user, row.Roles, warnings, ct);
        }

        _ = await db.SaveChangesAsync(ct);
        cache.InvalidateUser(user.Id);
        return new CoreUserResult(coreUserId, true, warnings.Count > 0 ? string.Join(' ', warnings) : null);
    }

    private async Task<UserEntity?> FindAsync(string coreUserId, CoreUserRow row, CancellationToken ct)
    {
        IQueryable<UserEntity> users = db.UserEntities.Where(u => !u.IsDeleted);
        if (await users.FirstOrDefaultAsync(u => u.CoreUserId == coreUserId, ct) is { } linked)
        {
            return linked;
        }

        users = users.Where(u => u.CoreUserId == null);
        if (Clean(row.EmployeeCode) is { } code
            && await users.Where(u => u.Employee!.Code == code && !u.Employee.IsDeleted).Take(2).ToListAsync(ct) is [var byCode])
        {
            return byCode;
        }

        if (Clean(row.Email)?.ToLowerInvariant() is not { } email)
        {
            return null;
        }

        return await users.Where(u => u.Email!.ToLower() == email || u.Username.ToLower() == email || u.Employee!.CompanyEmail!.ToLower() == email).Take(2).ToListAsync(ct) switch
        {
            [var byEmail] => byEmail,
            [_, _] => throw AppException.BadRequest($"Có nhiều tài khoản HRM dùng email {row.Email}."),
            _ => null,
        };
    }

    /// <summary>Tài khoản không có mật khẩu dùng được: người này chỉ vào qua Core.</summary>
    private async Task<UserEntity> CreateAsync(CoreUserRow row, List<string> warnings, CancellationToken ct)
    {
        string? code = Clean(row.EmployeeCode);
        EmployeeEntity? employee = code == null ? null : await db.EmployeeEntities.FirstOrDefaultAsync(e => !e.IsDeleted && e.Code == code && e.UserId == null
            && !db.UserEntities.Any(u => u.EmployeeId == e.Id), ct);
        UserEntity user = new()
        {
            Username = await FreeUsernameAsync(row, ct),
            Type = UserType.Employee,
            EmployeeId = employee?.Id,
            CompanyId = employee?.CompanyId,
            BranchId = employee?.BranchId,
            Email = Clean(row.Email)?.ToLowerInvariant(),
            PhoneNumber = Clean(row.Phone),
        };
        user.PasswordHash = hasher.HashPassword(user, AuthUserStore.NewToken());
        _ = db.UserEntities.Add(user);
        if (employee == null)
        {
            warnings.Add("Tài khoản mới chưa gắn hồ sơ nhân viên nào.");
        }
        else
        {
            employee.UserId = user.Id;
        }

        return user;
    }

    private async Task SetRolesAsync(UserEntity user, List<string> codes, List<string> warnings, CancellationToken ct)
    {
        var wanted = await db.RoleEntities.AsNoTracking().Where(r => !r.IsDeleted && r.IsActive && codes.Contains(r.Code)).Select(r => new { r.Id, r.Code }).ToListAsync(ct);
        warnings.AddRange(codes.Except(wanted.Select(r => r.Code)).Select(c => $"Không có vai trò {c}."));
        HashSet<Guid> ids = [.. wanted.Select(r => r.Id)];
        List<UserRoleEntity> current = await db.UserRoleEntities.Include(r => r.Role)
            .Where(r => !r.IsDeleted && (r.UserId == user.Id || (user.EmployeeId != null && r.EmployeeId == user.EmployeeId))).ToListAsync(ct);
        foreach (UserRoleEntity role in current.Where(r => r.FromCore && !ids.Contains(r.RoleId)))
        {
            if (role.Role.Code == RoleCodes.Admin && await IsLastAdminAsync(user, ct))
            {
                warnings.Add("Đây là quản trị viên cuối cùng của HRM nên giữ vai trò quản trị.");
                continue;
            }

            _ = db.UserRoleEntities.Remove(role);
        }

        db.UserRoleEntities.AddRange(ids.Except(current.Select(r => r.RoleId))
            .Select(id => new UserRoleEntity { UserId = user.Id, EmployeeId = user.EmployeeId, RoleId = id, FromCore = true }));
    }

    private async Task<bool> IsLastAdminAsync(UserEntity user, CancellationToken ct)
    {
        IQueryable<UserEntity> admins = db.UserEntities.Where(u => !u.IsDeleted && u.IsActive
            && (u.Type == UserType.Admin || u.UserRoles.Any(r => !r.IsDeleted && !r.Role.IsDeleted && r.Role.IsActive && r.Role.Code == RoleCodes.Admin)));
        return await admins.AnyAsync(u => u.Id == user.Id, ct) && !await admins.AnyAsync(u => u.Id != user.Id, ct);
    }

    private async Task<string> FreeUsernameAsync(CoreUserRow row, CancellationToken ct)
    {
        string name = (Clean(row.Email) ?? Clean(row.Username) ?? Clean(row.EmployeeCode) ?? "core").ToLowerInvariant();
        List<string> taken = await db.UserEntities.Where(u => u.Username.StartsWith(name)).Select(u => u.Username).ToListAsync(ct);
        return taken.Contains(name) ? Enumerable.Range(2, int.MaxValue - 2).Select(i => $"{name}{i}").First(n => !taken.Contains(n)) : name;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
