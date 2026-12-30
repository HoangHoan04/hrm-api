using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Services;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.VariablePay;

public sealed class PieceRateDto
{
    public Guid? Id { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string? Unit { get; set; }
    public decimal UnitPrice { get; set; }
    public Guid? CompanyId { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class VariablePayPageQuery : PagedRequest
{
    public int Year { get; set; }
    public int Month { get; set; }
    public Guid? EmployeeId { get; set; }
}

public sealed record PieceWorkDto(
    Guid Id, Guid EmployeeId, string EmployeeCode, string? EmployeeName, DateOnly WorkDate, Guid PieceRateId, string RateCode, string RateName, string? Unit,
    decimal Quantity, decimal UnitPrice, decimal Amount, string? Note);

public sealed class PieceWorkRow
{
    public string? EmployeeCode { get; set; }
    public DateOnly? WorkDate { get; set; }
    public string? RateCode { get; set; }
    public decimal Quantity { get; set; }
    public string? Note { get; set; }
}

public sealed record CommissionDto(
    Guid Id, Guid EmployeeId, string EmployeeCode, string? EmployeeName, int Year, int Month, string Source, string? Reference, decimal BaseAmount, decimal Amount, string? Note);

public sealed class CommissionRow
{
    public string? EmployeeCode { get; set; }

    /// <summary>Id tài khoản Core, dùng khi hai phân hệ cùng nối Core.</summary>
    public string? CoreUserId { get; set; }
    public string? Email { get; set; }
    public string? Reference { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
}

public sealed class ImportCommissionRequest
{
    public int Year { get; set; }
    public int Month { get; set; }
    public string? Source { get; set; }
    public List<CommissionRow> Rows { get; set; } = [];
}

/// <param name="Unmatched">Dòng không tìm thấy nhân viên, kèm mã hoặc email đã gửi.</param>
public sealed record ImportCommissionResult(int Saved, decimal TotalAmount, IReadOnlyList<string> Unmatched);

/// <summary>Đơn giá, sản lượng và hoa hồng. Kỳ lương đã duyệt thì không sửa được số của người đó nữa.</summary>
public sealed class PieceWorkService(IApplicationDbContext db, ICurrentUserService currentUser, IDataScopeService dataScope)
{
    private const int MaxRows = 5000;
    private const string Manual = "MANUAL";

    public async Task<List<PieceRateDto>> RatesAsync(CancellationToken ct)
        => await db.PieceRateEntities.AsNoTracking().Where(x => !x.IsDeleted).OrderBy(x => x.Code)
            .Select(x => new PieceRateDto { Id = x.Id, Code = x.Code, Name = x.Name, Unit = x.Unit, UnitPrice = x.UnitPrice, CompanyId = x.CompanyId, IsActive = x.IsActive }).ToListAsync(ct);

    public async Task<Guid> SaveRateAsync(PieceRateDto request, CancellationToken ct)
    {
        string code = request.Code?.Trim().ToUpperInvariant() ?? string.Empty;
        if (code.Length == 0 || string.IsNullOrWhiteSpace(request.Name) || request.UnitPrice <= 0)
        {
            throw new BusinessException("Vui lòng nhập mã, tên và đơn giá lớn hơn 0.");
        }

        if (await db.PieceRateEntities.AnyAsync(x => !x.IsDeleted && x.Code == code && x.Id != request.Id, ct))
        {
            throw new BusinessException($"Đã có đơn giá mã {code}.");
        }

        PieceRateEntity? entity;
        if (request.Id is { } id)
        {
            entity = await db.PieceRateEntities.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy đơn giá.");
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = currentUser.UserId;
        }
        else
        {
            db.PieceRateEntities.Add(entity = new PieceRateEntity { CreatedBy = currentUser.UserId ?? Guid.Empty });
        }

        entity.Code = code;
        entity.Name = request.Name.Trim();
        entity.Unit = string.IsNullOrWhiteSpace(request.Unit) ? null : request.Unit.Trim();
        entity.UnitPrice = request.UnitPrice;
        entity.CompanyId = request.CompanyId;
        entity.IsActive = request.IsActive;
        await db.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task<PagedResult<PieceWorkDto>> PageAsync(VariablePayPageQuery request, CancellationToken ct)
    {
        (DateOnly from, DateOnly to) = Period(request.Year, request.Month);
        IQueryable<PieceWorkEntity> query = await db.PieceWorkEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && x.WorkDate >= from && x.WorkDate < to && (request.EmployeeId == null || x.EmployeeId == request.EmployeeId))
            .ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.PayrollPieceworkView, ct);
        int total = await query.CountAsync(ct);
        List<PieceWorkDto> rows = await query.OrderByDescending(x => x.WorkDate).ThenBy(x => x.Employee!.Code).ThenBy(x => x.Id)
            .Skip((request.PageIndex - 1) * request.PageSize).Take(request.PageSize)
            .Select(x => new PieceWorkDto(x.Id, x.EmployeeId, x.Employee!.Code, x.Employee.FullName, x.WorkDate, x.PieceRateId, x.PieceRate!.Code, x.PieceRate.Name, x.PieceRate.Unit,
                x.Quantity, x.UnitPrice, x.Amount, x.Note)).ToListAsync(ct);
        return new PagedResult<PieceWorkDto>(rows, total, request.PageIndex, request.PageSize);
    }

    /// <summary>Ghi nhiều dòng một lần. Có dòng sai thì không ghi dòng nào và nói rõ dòng sai.</summary>
    public async Task<int> AddAsync(List<PieceWorkRow> rows, CancellationToken ct)
    {
        CheckCount(rows.Count);
        Dictionary<string, Guid> employees = await EmployeesByCodeAsync(rows.Select(x => x.EmployeeCode), PermissionCodes.PayrollPieceworkManage, ct);
        Dictionary<string, PieceRateEntity> rates = (await db.PieceRateEntities.AsNoTracking().Where(x => !x.IsDeleted && x.IsActive).ToListAsync(ct)).ToDictionary(x => x.Code);
        List<string> errors = [];
        List<PieceWorkEntity> entities = [];
        for (int i = 0; i < rows.Count; i++)
        {
            PieceWorkRow row = rows[i];
            PieceRateEntity? rate = null;
            string? error = !employees.TryGetValue(Key(row.EmployeeCode), out Guid employeeId) ? $"không có nhân viên \"{row.EmployeeCode}\""
                : row.WorkDate is null ? "chưa có ngày"
                : !rates.TryGetValue(Key(row.RateCode), out rate) ? $"không có đơn giá \"{row.RateCode}\""
                : row.Quantity <= 0 ? "sản lượng phải lớn hơn 0" : null;
            if (error is not null)
            {
                errors.Add($"Dòng {i + 1}: {error}.");
                continue;
            }

            entities.Add(new PieceWorkEntity
            {
                EmployeeId = employeeId,
                WorkDate = row.WorkDate!.Value,
                PieceRateId = rate!.Id,
                Quantity = row.Quantity,
                UnitPrice = rate.UnitPrice,
                Amount = Math.Round(row.Quantity * rate.UnitPrice, 0, MidpointRounding.AwayFromZero),
                Note = string.IsNullOrWhiteSpace(row.Note) ? null : row.Note.Trim(),
                CreatedBy = currentUser.UserId ?? Guid.Empty,
            });
        }

        ThrowIfAny(errors);
        foreach (var month in entities.GroupBy(x => new { x.WorkDate.Year, x.WorkDate.Month }))
        {
            await EnsureOpenAsync(month.Select(x => x.EmployeeId), month.Key.Year, month.Key.Month, ct);
        }

        db.PieceWorkEntities.AddRange(entities);
        await db.SaveChangesAsync(ct);
        return entities.Count;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        PieceWorkEntity entity = await (await db.PieceWorkEntities.Where(x => x.Id == id && !x.IsDeleted)
            .ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.PayrollPieceworkManage, ct)).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Không tìm thấy dòng sản lượng.");
        await EnsureOpenAsync([entity.EmployeeId], entity.WorkDate.Year, entity.WorkDate.Month, ct);
        entity.IsDeleted = true;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = currentUser.UserId;
        await db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<CommissionDto>> CommissionsAsync(VariablePayPageQuery request, CancellationToken ct)
    {
        _ = Period(request.Year, request.Month);
        IQueryable<CommissionEntity> query = await db.CommissionEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && x.Year == request.Year && x.Month == request.Month && (request.EmployeeId == null || x.EmployeeId == request.EmployeeId))
            .ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.PayrollPieceworkView, ct);
        int total = await query.CountAsync(ct);
        List<CommissionDto> rows = await query.OrderBy(x => x.Employee!.Code).ThenBy(x => x.Source).ThenBy(x => x.Id)
            .Skip((request.PageIndex - 1) * request.PageSize).Take(request.PageSize)
            .Select(x => new CommissionDto(x.Id, x.EmployeeId, x.Employee!.Code, x.Employee.FullName, x.Year, x.Month, x.Source, x.Reference, x.BaseAmount, x.Amount, x.Note)).ToListAsync(ct);
        return new PagedResult<CommissionDto>(rows, total, request.PageIndex, request.PageSize);
    }

    /// <summary>Nhận hoa hồng cả kỳ của một nơi gửi và thay toàn bộ phần cũ của nơi đó, nên gửi lại không bị cộng đôi.</summary>
    public async Task<ImportCommissionResult> ImportCommissionsAsync(ImportCommissionRequest request, string? source, CancellationToken ct)
    {
        _ = Period(request.Year, request.Month);
        CheckCount(request.Rows.Count, allowEmpty: true);
        source = (source ?? Manual).Trim().ToUpperInvariant();
        source = source.Length is 0 or > 30 ? Manual : source;
        Guid? companyId = currentUser.CompanyId;

        List<string> codes = Keys(request.Rows.Select(x => x.EmployeeCode)), emails = [.. Keys(request.Rows.Select(x => x.Email)).Select(x => x.ToLowerInvariant())];
        List<string> coreIds = [.. request.Rows.Select(x => x.CoreUserId?.Trim() ?? string.Empty).Where(x => x.Length > 0).Distinct()];
        var people = await db.EmployeeEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && (companyId == null || x.CompanyId == companyId))
            .Where(x => codes.Contains(x.Code.ToUpper()) || emails.Contains(x.Email.ToLower()) || (x.CompanyEmail != null && emails.Contains(x.CompanyEmail.ToLower()))
                || db.UserEntities.Any(u => u.Id == x.UserId && !u.IsDeleted && u.CoreUserId != null && coreIds.Contains(u.CoreUserId)))
            .Select(x => new
            {
                x.Id,
                Code = x.Code.ToUpper(),
                Email = x.Email.ToLower(),
                CompanyEmail = x.CompanyEmail == null ? null : x.CompanyEmail.ToLower(),
                CoreUserId = db.UserEntities.Where(u => u.Id == x.UserId && !u.IsDeleted).Select(u => u.CoreUserId).FirstOrDefault(),
            }).ToListAsync(ct);

        List<string> unmatched = [];
        List<CommissionEntity> entities = [];
        foreach (CommissionRow row in request.Rows)
        {
            string code = Key(row.EmployeeCode), email = Key(row.Email).ToLowerInvariant(), core = row.CoreUserId?.Trim() ?? string.Empty;
            var person = people.FirstOrDefault(x => core.Length > 0 && x.CoreUserId == core) ?? people.FirstOrDefault(x => code.Length > 0 && x.Code == code);
            if (person is null && email.Length > 0)
            {
                // Email cá nhân có thể trùng giữa hai hồ sơ, khi đó không đoán
                var same = people.Where(x => x.Email == email || x.CompanyEmail == email).ToList();
                person = same.Count == 1 ? same[0] : null;
            }

            if (person is null)
            {
                unmatched.Add(row.EmployeeCode ?? row.Email ?? row.CoreUserId ?? "?");
                continue;
            }

            entities.Add(new CommissionEntity
            {
                EmployeeId = person.Id,
                Year = request.Year,
                Month = request.Month,
                Source = source,
                Reference = string.IsNullOrWhiteSpace(row.Reference) ? null : row.Reference.Trim(),
                BaseAmount = row.BaseAmount,
                Amount = Math.Round(row.Amount, 0, MidpointRounding.AwayFromZero),
                Note = string.IsNullOrWhiteSpace(row.Note) ? null : row.Note.Trim(),
                CreatedBy = currentUser.UserId ?? Guid.Empty,
            });
        }

        List<CommissionEntity> old = await db.CommissionEntities
            .Where(x => !x.IsDeleted && x.Year == request.Year && x.Month == request.Month && x.Source == source && (companyId == null || x.Employee!.CompanyId == companyId)).ToListAsync(ct);
        Dictionary<Guid, decimal> before = old.GroupBy(x => x.EmployeeId).ToDictionary(x => x.Key, x => x.Sum(c => c.Amount));
        Dictionary<Guid, decimal> after = entities.GroupBy(x => x.EmployeeId).ToDictionary(x => x.Key, x => x.Sum(c => c.Amount));
        await EnsureOpenAsync(before.Keys.Union(after.Keys).Where(x => before.GetValueOrDefault(x) != after.GetValueOrDefault(x)), request.Year, request.Month, ct);

        foreach (CommissionEntity row in old)
        {
            row.IsDeleted = true;
            row.UpdatedAt = DateTime.UtcNow;
            row.UpdatedBy = currentUser.UserId;
        }

        db.CommissionEntities.AddRange(entities);
        await db.SaveChangesAsync(ct);
        return new ImportCommissionResult(entities.Count, entities.Sum(x => x.Amount), unmatched);
    }

    private async Task<Dictionary<string, Guid>> EmployeesByCodeAsync(IEnumerable<string?> codes, string permission, CancellationToken ct)
    {
        List<string> keys = Keys(codes);
        var rows = await (await db.EmployeeEntities.AsNoTracking().Where(x => !x.IsDeleted && keys.Contains(x.Code.ToUpper()))
            .ApplyEmployeeDataScopeAsync(dataScope, permission, ct)).Select(x => new { x.Id, Code = x.Code.ToUpper() }).ToListAsync(ct);
        return rows.GroupBy(x => x.Code).ToDictionary(x => x.Key, x => x.First().Id);
    }

    private async Task EnsureOpenAsync(IEnumerable<Guid> employeeIds, int year, int month, CancellationToken ct)
    {
        List<Guid> ids = [.. employeeIds.Distinct()];
        List<string> locked = await db.SalaryEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && x.Year == year && x.Month == month && ids.Contains(x.EmployeeId) && (x.Status == SalaryStatus.Approved || x.Status == SalaryStatus.Paid))
            .Select(x => x.Employee!.Code).Take(5).ToListAsync(ct);
        if (locked.Count > 0)
        {
            throw new BusinessException($"Phiếu lương {month:00}/{year} của {string.Join(", ", locked)} đã duyệt, không sửa số của kỳ này được. Hãy ghi vào kỳ sau.");
        }
    }

    private static (DateOnly From, DateOnly To) Period(int year, int month)
        => year is < 2000 or > 2100 || month is < 1 or > 12 ? throw new BusinessException("Năm/tháng không hợp lệ.") : (new DateOnly(year, month, 1), new DateOnly(year, month, 1).AddMonths(1));

    private static void CheckCount(int count, bool allowEmpty = false)
    {
        if ((count == 0 && !allowEmpty) || count > MaxRows)
        {
            throw new BusinessException(count == 0 ? "Chưa có dòng nào." : $"Mỗi lần gửi tối đa {MaxRows} dòng.");
        }
    }

    private static void ThrowIfAny(List<string> errors)
    {
        if (errors.Count > 0)
        {
            throw new BusinessException(string.Join(" ", errors.Take(8)) + (errors.Count > 8 ? $" Và {errors.Count - 8} dòng sai khác." : string.Empty));
        }
    }

    private static string Key(string? value) => value?.Trim().ToUpperInvariant() ?? string.Empty;

    private static List<string> Keys(IEnumerable<string?> values) => [.. values.Select(Key).Where(x => x.Length > 0).Distinct()];
}
