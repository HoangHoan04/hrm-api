using HrmApi.Application.Common.Constants;
using HrmApi.Domain.Entities.Permission;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmApi.Infrastructure.Persistence;

/// <summary>
/// Gán quyền mặc định cho vai trò HR, MANAGER, EMPLOYEE trên CSDL mới. Vai trò đã từng được gán quyền thì không đụng tới.
/// </summary>
public static class RolePermissionBootstrap
{
    private static readonly Dictionary<string, (string[] Codes, string Scope)> Defaults = new()
    {
        [RoleCodes.Hr] = (RbacPermissionCatalog.HrCodes, DataScope.All),
        [RoleCodes.Manager] = (RbacPermissionCatalog.ManagerCodes, DataScope.Department),
        [RoleCodes.Employee] = (RbacPermissionCatalog.EmployeeCodes, DataScope.Own),
    };

    public static async Task ApplyAsync(ApplicationDbContext context, ILogger logger)
    {
        var codes = Defaults.Keys.ToList();
        var roles = await context.RoleEntities.AsNoTracking()
            .Where(x => codes.Contains(x.Code) && !x.IsDeleted && !context.RolePermissionEntities.Any(p => p.RoleId == x.Id))
            .Select(x => new { x.Id, x.Code })
            .ToListAsync();
        foreach (var role in roles)
        {
            var (permissions, scope) = Defaults[role.Code];
            context.RolePermissionEntities.AddRange(permissions.Distinct().Select(code => new RolePermissionEntity
            {
                RoleId = role.Id,
                PermissionCode = code,
                DataScope = scope,
            }));
            logger.LogInformation("Gán quyền mặc định cho vai trò {Role}", role.Code);
        }

        await context.SaveChangesAsync();
    }
}
