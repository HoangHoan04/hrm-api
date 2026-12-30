using System.Text.Json;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmApi.Application.Features.Core;

public sealed record DirectoryDepartment(string ExternalId, string Code, string Name, string? ParentExternalId, string? ManagerExternalId);

public sealed record DirectoryEmployee(
    string ExternalId, string EmployeeCode, string FullName, string? Email, string? Phone, string? DepartmentExternalId, string? PositionCode, string? PositionName,
    string? ManagerExternalId, string Status, DateOnly StartDate, DateOnly? EndDate);

/// <summary>Gửi phòng ban và nhân viên sang Core để Core tạo, đổi vai trò và khóa tài khoản trên mọi phân hệ.</summary>
public sealed class CoreDirectoryService(IApplicationDbContext db, ICoreClient core, ILogger<CoreDirectoryService> logger)
{
    private const int BatchSize = 500;

    /// <summary>Hồ sơ đã xóa vẫn được báo nghỉ thêm một thời gian, phòng khi lúc xóa không gọi được Core.</summary>
    private static readonly TimeSpan DeletedWindow = TimeSpan.FromDays(30);

    /// <param name="since">Chỉ gửi hồ sơ đổi từ lúc này; null là gửi đủ danh sách.</param>
    /// <returns>Số nhân viên đã gửi.</returns>
    public async Task<int> SyncAsync(DateTime? since, CancellationToken ct)
    {
        List<DirectoryDepartment> departments = await db.DepartmentEntities.AsNoTracking()
            .Where(d => !d.IsDeleted && (since == null || (d.UpdatedAt ?? d.CreatedAt) >= since)).OrderBy(d => d.Level).ThenBy(d => d.Code)
            .Select(d => new DirectoryDepartment(d.Id.ToString(), d.Code, d.Name, d.ParentDepartmentId.ToString(), d.ManagerId.ToString()))
            .ToListAsync(ct);
        DateTime deletedAfter = since ?? DateTime.UtcNow - DeletedWindow;
        List<EmployeeEntity> people = await db.EmployeeEntities.AsNoTracking().Include(e => e.Position!.PositionMaster)
            .Where(e => since == null || (e.UpdatedAt ?? e.CreatedAt) >= since)
            .Where(e => !e.IsDeleted || (e.UpdatedAt ?? e.CreatedAt) >= deletedAfter)
            .OrderBy(e => e.Code).ThenBy(e => e.Id).ToListAsync(ct);
        if (departments.Count == 0 && people.Count == 0)
        {
            return 0;
        }

        DateOnly today = BusinessDateHelper.Today();
        List<DirectoryEmployee[]> batches = [.. people.Select(e => Map(e, today)).Chunk(BatchSize)];
        if (batches.Count == 0)
        {
            batches.Add([]);
        }

        string batchId = Guid.NewGuid().ToString("N");
        for (int i = 0; i < batches.Count; i++)
        {
            JsonElement result = await core.SendAsync(HttpMethod.Post, "api/directory/sync", new
            {
                full = since == null,
                batchId = since == null ? batchId : null,
                last = i == batches.Count - 1,
                departments = i == 0 ? departments.Select(d => d with { ParentExternalId = Blank(d.ParentExternalId), ManagerExternalId = Blank(d.ManagerExternalId) }) : [],
                employees = batches[i],
            }, ct);
            if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("errors", out JsonElement errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
            {
                logger.LogWarning("Core không nhận {Count} hồ sơ nhân viên: {Errors}", errors.GetArrayLength(), string.Join("; ", errors.EnumerateArray().Take(10).Select(e => e.ToString())));
            }
        }

        return people.Count;
    }

    private static DirectoryEmployee Map(EmployeeEntity e, DateOnly today)
    {
        DateOnly? end = e.ResignationDate.HasValue ? DateOnly.FromDateTime(e.ResignationDate.Value) : null;
        // Ngày nghỉ còn ở phía trước thì vẫn là đang làm; danh sách đủ gửi mỗi ngày sẽ báo nghỉ khi tới hạn
        string status = e.IsDeleted || end <= today ? "TERMINATED" : e.Status switch
        {
            EmployeeWorkStatus.Resigned or EmployeeWorkStatus.Retired => "TERMINATED",
            EmployeeWorkStatus.Probation => "PROBATION",
            EmployeeWorkStatus.OnLeave or EmployeeWorkStatus.Suspended => "ON_LEAVE",
            _ => "WORKING",
        };
        string name = string.IsNullOrWhiteSpace(e.FullName) ? $"{e.LastName} {e.FirstName}".Trim() : e.FullName;
        return new DirectoryEmployee(
            e.Id.ToString(), e.Code, name, Blank(e.CompanyEmail), Blank(e.Phone), e.DepartmentId?.ToString(), e.Position?.PositionMaster?.Code, e.Position?.PositionMaster?.Name,
            e.DirectManagerId?.ToString(), status, DateOnly.FromDateTime(e.JoinDate), e.IsDeleted ? end ?? DateOnly.FromDateTime(e.UpdatedAt ?? e.CreatedAt) : end);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
