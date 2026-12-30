using HrmApi.Domain.Entities.Permission;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Organization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Tests;

/// <summary>Dựng công ty, nhân viên và tài khoản đăng nhập cho các bài thử.</summary>
internal static class People
{
    public static Task<Guid> CompanyAsync(this ApiFactory api, Action<CompanyEntity>? configure = null) => api.WithDbAsync(async db =>
    {
        CompanyEntity company = new() { Code = Code("CT"), Name = "Công ty thử" };
        configure?.Invoke(company);
        db.Add(company);
        await db.SaveChangesAsync();
        return company.Id;
    });

    public static Task<(Guid Id, string Username)> EmployeeAsync(
        this ApiFactory api, Guid companyId, string role = "EMPLOYEE", Action<EmployeeEntity>? configure = null) => api.WithDbAsync(async db =>
    {
        EmployeeEntity employee = new()
        {
            Code = Code("NV"),
            FirstName = "An",
            LastName = "Nguyễn",
            FullName = "Nguyễn An",
            CompanyId = companyId,
            JoinDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        configure?.Invoke(employee);
        UserEntity user = new() { Username = Code("u"), EmployeeId = employee.Id, CompanyId = companyId };
        user.PasswordHash = new PasswordHasher<UserEntity>().HashPassword(user, ApiFactory.UserPassword);
        employee.UserId = user.Id;
        db.AddRange(employee, user);
        var roleId = await db.RoleEntities.Where(x => x.Code == role && !x.IsDeleted).Select(x => x.Id).FirstAsync();
        db.Add(new UserRoleEntity { UserId = user.Id, EmployeeId = employee.Id, RoleId = roleId });
        await db.SaveChangesAsync();
        return (employee.Id, user.Username);
    });

    public static string Code(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..12].ToUpperInvariant();
}
