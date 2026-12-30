using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Timekeeping;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.External;

public sealed record ExternalEmployeeDto(
    Guid Id, string Code, string FullName, string? CompanyEmail, Guid? CompanyId, Guid? BranchId, string? BranchCode,
    Guid? DepartmentId, string? DepartmentCode, string? DepartmentName, Guid? DirectManagerId, string? Status, DateTime JoinDate,
    DateTime? ResignationDate, DateTime UpdatedAt);

public sealed record ExternalUnitDto(Guid Id, string Code, string Name, Guid? ParentId, Guid? CompanyId, Guid? BranchId, bool IsActive);

public sealed record ExternalTimekeepingSummaryDto(
    Guid EmployeeId, string EmployeeCode, int Year, int Month, int WorkingDays, int LeaveDays, int AbsentDays, int LateDays,
    int TotalWorkedMinutes, int TotalOtMinutes, int TotalNightMinutes, decimal PaidDays);

/// <summary>
/// Dữ liệu cho hệ thống ngoài gọi bằng khóa API. Khóa gắn công ty chỉ thấy công ty đó.
/// Không trả CCCD, lương, tài khoản ngân hàng, số điện thoại cá nhân.
/// </summary>
public sealed class ExternalQueries(IApplicationDbContext context, ICurrentUserService currentUser)
{
    private const int MaxPageSize = 500;

    /// <param name="updatedSince">Chỉ lấy hồ sơ đổi từ thời điểm này, để đồng bộ tăng dần.</param>
    public async Task<PagedResult<ExternalEmployeeDto>> GetEmployeesAsync(DateTime? updatedSince, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Clamp(page, pageSize);
        IQueryable<EmployeeEntity> query = context.EmployeeEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && (currentUser.CompanyId == null || x.CompanyId == currentUser.CompanyId));
        if (updatedSince.HasValue)
        {
            DateTime since = updatedSince.Value.ToUniversalTime();
            query = query.Where(x => (x.UpdatedAt ?? x.CreatedAt) >= since);
        }

        int total = await query.CountAsync(ct);
        List<ExternalEmployeeDto> rows = await query.OrderBy(x => x.Code).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new ExternalEmployeeDto(
                x.Id, x.Code, x.FullName ?? (x.LastName + " " + x.FirstName), x.CompanyEmail, x.CompanyId,
                x.BranchId, x.Branch == null ? null : x.Branch.Code,
                x.DepartmentId, x.Department == null ? null : x.Department.Code, x.Department == null ? null : x.Department.Name,
                x.DirectManagerId, x.Status, x.JoinDate, x.ResignationDate, x.UpdatedAt ?? x.CreatedAt))
            .ToListAsync(ct);
        return new PagedResult<ExternalEmployeeDto>(rows, total, page, pageSize);
    }

    public Task<List<ExternalUnitDto>> GetBranchesAsync(CancellationToken ct) => context.BranchEntities.AsNoTracking()
        .Where(x => !x.IsDeleted && (currentUser.CompanyId == null || x.CompanyId == currentUser.CompanyId))
        .OrderBy(x => x.Code)
        .Select(x => new ExternalUnitDto(x.Id, x.Code, x.Name, x.ParentBranchId, x.CompanyId, null, x.IsActive))
        .ToListAsync(ct);

    public Task<List<ExternalUnitDto>> GetDepartmentsAsync(CancellationToken ct) => context.DepartmentEntities.AsNoTracking()
        .Where(x => !x.IsDeleted && (currentUser.CompanyId == null || x.CompanyId == currentUser.CompanyId))
        .OrderBy(x => x.Code)
        .Select(x => new ExternalUnitDto(x.Id, x.Code, x.Name, x.ParentDepartmentId, x.CompanyId, x.BranchId, x.IsActive))
        .ToListAsync(ct);

    public async Task<PagedResult<ExternalTimekeepingSummaryDto>> GetTimekeepingSummariesAsync(
        int year, int month, int page, int pageSize, CancellationToken ct)
    {
        if (year < 2000 || month is < 1 or > 12)
        {
            throw new BusinessException("Năm/tháng không hợp lệ.");
        }

        (page, pageSize) = Clamp(page, pageSize);
        IQueryable<TimekeepingSummaryEntity> query = context.TimekeepingSummaryEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && x.Year == year && x.Month == month && x.Employee != null && !x.Employee.IsDeleted
                && (currentUser.CompanyId == null || x.Employee.CompanyId == currentUser.CompanyId));
        int total = await query.CountAsync(ct);
        List<ExternalTimekeepingSummaryDto> rows = await query.OrderBy(x => x.Employee!.Code).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new ExternalTimekeepingSummaryDto(
                x.EmployeeId, x.Employee!.Code, x.Year, x.Month, x.WorkingDays, x.LeaveDays, x.AbsentDays, x.LateDays,
                x.TotalWorkedMinutes, x.TotalOtMinutes, x.TotalNightMinutes, x.PaidDays))
            .ToListAsync(ct);
        return new PagedResult<ExternalTimekeepingSummaryDto>(rows, total, page, pageSize);
    }

    private static (int Page, int PageSize) Clamp(int page, int pageSize) => (Math.Max(1, page), Math.Clamp(pageSize, 1, MaxPageSize));
}
