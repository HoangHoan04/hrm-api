using System.Text.RegularExpressions;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.DTOs.Salary;
using HrmApi.Application.Features.Salaries.Commands;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.VariablePay;

public sealed class SalaryFormulaDto
{
    public Guid? Id { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? ItemType { get; set; }
    public string? Expression { get; set; }
    public bool IsTaxable { get; set; } = true;
    public Guid? CompanyId { get; set; }
    public Guid? SalaryConfigId { get; set; }
    public string? SalaryConfigName { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class TrySalaryFormulaRequest
{
    public SalaryFormulaDto Formula { get; set; } = new();
    public Guid EmployeeId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
}

public sealed record FormulaVariableValue(string Code, string Name, decimal Value);

public sealed record TrySalaryFormulaResult(
    decimal Value, decimal NetBefore, decimal NetAfter, IReadOnlyList<FormulaVariableValue> Variables, IReadOnlyList<SalaryLineItemDto> LineItems, IReadOnlyList<string> Warnings);

public sealed record SalaryFormulaVariablesDto(IReadOnlyList<FormulaVariable> Variables, IReadOnlyList<FormulaVariable> Replaceable);

/// <summary>Công thức lương công ty tự khai, thử được trên một nhân viên và một kỳ thật trước khi dùng.</summary>
public sealed partial class SalaryFormulaService(IApplicationDbContext db, ICurrentUserService currentUser)
{
    public async Task<List<SalaryFormulaDto>> ListAsync(CancellationToken ct)
        => [.. (await db.SalaryFormulaEntities.AsNoTracking().Include(x => x.SalaryConfig).Where(x => !x.IsDeleted)
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.Code).ToListAsync(ct)).Select(x => new SalaryFormulaDto
            {
                Id = x.Id, Code = x.Code, Name = x.Name, Description = x.Description, ItemType = x.ItemType, Expression = x.Expression, IsTaxable = x.IsTaxable,
                CompanyId = x.CompanyId, SalaryConfigId = x.SalaryConfigId, SalaryConfigName = x.SalaryConfig?.Name, DisplayOrder = x.DisplayOrder, IsActive = x.IsActive,
            })];

    /// <summary>Biến dùng được và các khoản có sẵn mà công thức thay được bằng cách đặt trùng mã.</summary>
    public async Task<SalaryFormulaVariablesDto> VariablesAsync(CancellationToken ct)
    {
        List<FormulaVariable> replaceable =
        [
            new(SalaryItemCode.Basic, "Lương cơ bản theo công"), new(SalaryItemCode.Overtime, "Tăng ca"), new(SalaryItemCode.Night, "Làm đêm"),
            new(SalaryItemCode.PieceWork, "Lương sản phẩm"), new(SalaryItemCode.Commission, "Hoa hồng"), new("ALLOWANCE", "Phụ cấp trong lịch sử lương"),
            .. (await db.AllowanceEntities.AsNoTracking().Where(x => !x.IsDeleted && x.IsActive).OrderBy(x => x.DisplayOrder).Select(x => new { x.Code, x.Name }).ToListAsync(ct))
                .Select(x => new FormulaVariable(x.Code.ToUpperInvariant(), x.Name)),
        ];
        return new SalaryFormulaVariablesDto(FormulaVariables.All, replaceable);
    }

    public async Task<Guid> SaveAsync(SalaryFormulaDto request, CancellationToken ct)
    {
        SalaryFormulaEntity? entity = null;
        if (request.Id is { } id)
        {
            entity = await db.SalaryFormulaEntities.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy công thức.");
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = currentUser.UserId;
        }
        else
        {
            db.SalaryFormulaEntities.Add(entity = new SalaryFormulaEntity { CreatedBy = currentUser.UserId ?? Guid.Empty });
        }

        await FillAsync(entity, request, ct);
        await db.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        SalaryFormulaEntity entity = await db.SalaryFormulaEntities.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy công thức.");
        List<SalaryFormulaEntity> others = await db.SalaryFormulaEntities.AsNoTracking().Where(x => !x.IsDeleted && x.IsActive && x.Id != id).ToListAsync(ct);
        if (others.FirstOrDefault(x => Names(x.Expression).Contains(entity.Code)) is { } user && !others.Any(x => x.Code == entity.Code))
        {
            throw new BusinessException($"Công thức {user.Code} đang dùng {entity.Code}, hãy sửa công thức đó trước.");
        }

        entity.IsDeleted = true;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = currentUser.UserId;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Tính lương thử cho một người, so thực lĩnh trước và sau khi có công thức. Không ghi gì.</summary>
    public async Task<TrySalaryFormulaResult> TryAsync(TrySalaryFormulaRequest request, CancellationToken ct)
    {
        SalaryFormulaEntity draft = new() { Id = request.Formula.Id ?? Guid.NewGuid() };
        await FillAsync(draft, request.Formula, ct);
        // Chạy thử thì luôn áp dụng, dù công thức dành cho nhóm khác hoặc đang tắt
        draft.CompanyId = null;
        draft.SalaryConfigId = null;
        PayrollPreviewItemDto before = await PreviewAsync(null), after = await PreviewAsync(draft);
        if (!after.Variables.TryGetValue(draft.Code, out decimal value))
        {
            throw new BusinessException(after.SkipReason ?? after.Warnings.LastOrDefault(x => x.Contains(draft.Code)) ?? "Không tính được công thức.");
        }

        IReadOnlyCollection<string> used = FormulaExpression.Parse(draft.Expression).Names;
        Dictionary<string, string> names = FormulaVariables.All.ToDictionary(x => x.Code, x => x.Name);
        return new TrySalaryFormulaResult(value, before.NetSalary, after.NetSalary,
            [.. used.Select(x => new FormulaVariableValue(x, names.GetValueOrDefault(x, x), after.Variables.GetValueOrDefault(x)))], after.LineItems, after.Warnings);

        async Task<PayrollPreviewItemDto> PreviewAsync(SalaryFormulaEntity? formula)
        {
            PayrollPreviewResultDto result = await new PayrollRunEngine(db).PreviewAsync(
                new PayrollRunRequest { Year = request.Year, Month = request.Month, EmployeeIds = [request.EmployeeId], DraftFormula = formula, IgnoreExisting = true }, ct);
            return result.Items.FirstOrDefault() ?? throw new BusinessException("Nhân viên chưa có tổng hợp công trong kỳ này.");
        }
    }

    private async Task FillAsync(SalaryFormulaEntity entity, SalaryFormulaDto request, CancellationToken ct)
    {
        string code = request.Code?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!CodePattern().IsMatch(code))
        {
            throw new BusinessException("Mã gồm chữ không dấu, số và gạch dưới, bắt đầu bằng chữ, từ 2 đến 40 ký tự.");
        }

        if (FormulaVariables.Locked.Contains(code) || FormulaVariables.All.Any(x => x.Code == code))
        {
            throw new BusinessException($"Mã {code} là của hệ thống, không dùng cho công thức được.");
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new BusinessException("Vui lòng nhập tên khoản lương.");
        }

        string type = request.ItemType?.Trim().ToUpperInvariant() ?? SalaryItemType.Income;
        if (type is not (SalaryItemType.Income or SalaryItemType.Deduction))
        {
            throw new BusinessException("Loại khoản lương không hợp lệ.");
        }

        List<SalaryFormulaEntity> others = await db.SalaryFormulaEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Id != entity.Id).ToListAsync(ct);
        if (others.Any(x => x.Code == code && x.CompanyId == request.CompanyId && x.SalaryConfigId == request.SalaryConfigId))
        {
            throw new BusinessException($"Đã có công thức mã {code} cho cùng phạm vi.");
        }

        try
        {
            HashSet<string> known = [.. FormulaVariables.All.Select(x => x.Code), .. others.Where(x => x.DisplayOrder <= request.DisplayOrder).Select(x => x.Code)];
            if (FormulaExpression.Parse(request.Expression).Names.FirstOrDefault(x => !known.Contains(x)) is { } unknown)
            {
                throw new BusinessException(others.Any(x => x.Code == unknown)
                    ? $"{unknown} được tính sau công thức này. Hãy tăng số thứ tự của công thức đang sửa."
                    : $"Không có biến {unknown}.");
            }
        }
        catch (FormulaException e)
        {
            throw new BusinessException(e.Message);
        }

        entity.Code = code;
        entity.Name = request.Name.Trim();
        entity.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        entity.ItemType = type;
        entity.Expression = request.Expression!.Trim();
        entity.IsTaxable = request.IsTaxable;
        entity.CompanyId = request.CompanyId;
        entity.SalaryConfigId = request.SalaryConfigId;
        entity.DisplayOrder = request.DisplayOrder;
        entity.IsActive = request.IsActive;
    }

    private static IReadOnlyCollection<string> Names(string expression)
    {
        try
        {
            return FormulaExpression.Parse(expression).Names;
        }
        catch (FormulaException)
        {
            return [];
        }
    }

    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,39}$")]
    private static partial Regex CodePattern();
}
