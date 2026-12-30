using System.Globalization;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.VariablePay;

public sealed record FormulaVariable(string Code, string Name);

/// <summary>Các số một công thức lương được dùng.</summary>
public static class FormulaVariables
{
    public const string BasicSalary = "LUONG_CO_BAN";
    public const string BasicPaid = "LUONG_THEO_CONG";
    public const string StandardDays = "CONG_CHUAN";
    public const string PaidDays = "CONG_TINH_LUONG";
    public const string LeaveDays = "CONG_PHEP";
    public const string HolidayDays = "CONG_LE";
    public const string LateDays = "NGAY_DI_MUON";
    public const string LateMinutes = "PHUT_DI_MUON";
    public const string EarlyMinutes = "PHUT_VE_SOM";
    public const string AbsentDays = "NGAY_VANG";
    public const string OvertimeHours = "GIO_TANG_CA";
    public const string NightHours = "GIO_DEM";
    public const string Seniority = "THAM_NIEN";
    public const string Dependents = "SO_PHU_THUOC";
    public const string PieceWork = "LUONG_SAN_PHAM";
    public const string Quantity = "SAN_LUONG";
    public const string Commission = "HOA_HONG";
    public const string Revenue = "DOANH_SO";
    public const string TotalIncome = "TONG_THU_NHAP";

    public static readonly IReadOnlyList<FormulaVariable> All =
    [
        new(BasicSalary, "Lương cơ bản đủ tháng"),
        new(BasicPaid, "Lương cơ bản theo ngày công"),
        new(StandardDays, "Công chuẩn của tháng"),
        new(PaidDays, "Ngày công tính lương"),
        new(LeaveDays, "Ngày phép có lương"),
        new(HolidayDays, "Ngày lễ"),
        new(LateDays, "Số ngày đi muộn"),
        new(LateMinutes, "Số phút đi muộn"),
        new(EarlyMinutes, "Số phút về sớm"),
        new(AbsentDays, "Ngày vắng không phép"),
        new(OvertimeHours, "Giờ tăng ca"),
        new(NightHours, "Giờ làm đêm"),
        new(Seniority, "Số năm làm việc, tính tròn năm"),
        new(Dependents, "Số người phụ thuộc"),
        new(PieceWork, "Tổng lương sản phẩm trong tháng"),
        new(Quantity, "Tổng sản lượng trong tháng"),
        new(Commission, "Tổng hoa hồng trong tháng"),
        new(Revenue, "Doanh số tính hoa hồng trong tháng"),
        new(TotalIncome, "Tổng thu nhập của các khoản đứng trước"),
    ];

    /// <summary>Các khoản tính theo luật hoặc theo phiếu, công thức không được thay.</summary>
    public static readonly IReadOnlySet<string> Locked = new HashSet<string>
    {
        SalaryItemCode.Bhxh, SalaryItemCode.Bhyt, SalaryItemCode.Bhtn, SalaryItemCode.Pit, SalaryItemCode.Advance, SalaryItemCode.OtherDeduction, SalaryItemCode.Expense,
    };
}

/// <summary>Lương sản phẩm, hoa hồng và công thức tự khai, nạp một lần cho cả kỳ lương.</summary>
internal sealed class PayrollVariablePay
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    private ILookup<Guid, PieceWorkEntity> _pieces = Enumerable.Empty<PieceWorkEntity>().ToLookup(x => x.EmployeeId);
    private ILookup<Guid, CommissionEntity> _commissions = Enumerable.Empty<CommissionEntity>().ToLookup(x => x.EmployeeId);
    private List<(SalaryFormulaEntity Formula, FormulaExpression? Expression, string? Error)> _formulas = [];

    public static async Task<PayrollVariablePay> LoadAsync(IApplicationDbContext db, List<Guid> employeeIds, int year, int month, SalaryFormulaEntity? draft, CancellationToken ct)
    {
        DateOnly from = new(year, month, 1), to = from.AddMonths(1);
        List<SalaryFormulaEntity> formulas = await db.SalaryFormulaEntities.AsNoTracking().Where(x => !x.IsDeleted && x.IsActive).ToListAsync(ct);
        if (draft is not null)
        {
            _ = formulas.RemoveAll(x => x.Id == draft.Id);
            formulas.Add(draft);
        }

        return new PayrollVariablePay
        {
            _pieces = (await db.PieceWorkEntities.AsNoTracking().Include(x => x.PieceRate)
                .Where(x => !x.IsDeleted && employeeIds.Contains(x.EmployeeId) && x.WorkDate >= from && x.WorkDate < to).ToListAsync(ct)).ToLookup(x => x.EmployeeId),
            _commissions = (await db.CommissionEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && employeeIds.Contains(x.EmployeeId) && x.Year == year && x.Month == month).ToListAsync(ct)).ToLookup(x => x.EmployeeId),
            _formulas = [.. formulas.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Code).Select(x =>
            {
                try
                {
                    return (x, FormulaExpression.Parse(x.Expression), (string?)null);
                }
                catch (FormulaException e)
                {
                    return (x, (FormulaExpression?)null, e.Message);
                }
            })],
        };
    }

    public bool HasPay(Guid employeeId) => _pieces.Contains(employeeId) || _commissions.Contains(employeeId);

    public void AddPieceWorkAndCommission(Guid employeeId, List<SalaryLineItemEntity> lines)
    {
        int order = 60;
        foreach (IGrouping<Guid, PieceWorkEntity> group in _pieces[employeeId].GroupBy(x => x.PieceRateId).OrderBy(x => x.First().PieceRate?.Code))
        {
            PieceRateEntity? rate = group.First().PieceRate;
            lines.Add(PayrollLineFactory.Income(SalaryItemCode.PieceWork, $"Lương sản phẩm: {rate?.Name}", group.Sum(x => x.Amount), order++,
                $"{group.Sum(x => x.Quantity).ToString("#,0.##", Vietnamese)} {rate?.Unit}".TrimEnd()));
        }

        foreach (IGrouping<string, CommissionEntity> group in _commissions[employeeId].GroupBy(x => x.Source).OrderBy(x => x.Key))
        {
            decimal amount = group.Sum(x => x.Amount), revenue = group.Sum(x => x.BaseAmount);
            string? note = revenue > 0 ? $"Doanh số {revenue.ToString("#,0", Vietnamese)} đ" : null;
            if (amount > 0)
            {
                lines.Add(PayrollLineFactory.Income(SalaryItemCode.Commission, "Hoa hồng", amount, order++, note));
            }
            else if (amount < 0)
            {
                lines.Add(PayrollLineFactory.Deduction(SalaryItemCode.Commission, "Thu lại hoa hồng", -amount, 118, note));
            }
        }
    }

    public Dictionary<string, decimal> Variables(
        Guid employeeId, TimekeepingSummaryEntity summary, decimal basicFull, decimal basicPaid, decimal standardDays, decimal paidDays, DateTime joinDate, int dependents)
    {
        DateOnly end = new DateOnly(summary.Year, summary.Month, 1).AddMonths(1).AddDays(-1), join = DateOnly.FromDateTime(joinDate);
        int years = joinDate.Year < 1900 ? 0 : end.Year - join.Year;
        if (years > 0 && join.AddYears(years) > end)
        {
            years--;
        }

        return new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            [FormulaVariables.BasicSalary] = basicFull,
            [FormulaVariables.BasicPaid] = basicPaid,
            [FormulaVariables.StandardDays] = standardDays,
            [FormulaVariables.PaidDays] = paidDays,
            [FormulaVariables.LeaveDays] = summary.PaidLeaveDays,
            [FormulaVariables.HolidayDays] = summary.HolidayDays,
            [FormulaVariables.LateDays] = summary.LateDays,
            [FormulaVariables.LateMinutes] = summary.TotalLateMinutes,
            [FormulaVariables.EarlyMinutes] = summary.TotalEarlyMinutes,
            [FormulaVariables.AbsentDays] = summary.AbsentDays,
            [FormulaVariables.OvertimeHours] = summary.TotalOtMinutes / 60m,
            [FormulaVariables.NightHours] = summary.TotalNightMinutes / 60m,
            [FormulaVariables.Seniority] = Math.Max(0, years),
            [FormulaVariables.Dependents] = dependents,
            [FormulaVariables.PieceWork] = _pieces[employeeId].Sum(x => x.Amount),
            [FormulaVariables.Quantity] = _pieces[employeeId].Sum(x => x.Quantity),
            [FormulaVariables.Commission] = _commissions[employeeId].Sum(x => x.Amount),
            [FormulaVariables.Revenue] = _commissions[employeeId].Sum(x => x.BaseAmount),
        };
    }

    /// <summary>Tính các công thức theo thứ tự. Kết quả của công thức trước dùng được ở công thức sau bằng chính mã của nó.</summary>
    public void ApplyFormulas(Guid? companyId, Guid? configId, List<SalaryLineItemEntity> lines, Dictionary<string, decimal> variables, List<string> warnings)
    {
        int order = 70;
        foreach ((SalaryFormulaEntity formula, FormulaExpression? expression, string? error) in _formulas)
        {
            if ((formula.CompanyId is { } company && company != companyId) || (formula.SalaryConfigId is { } config && config != configId))
            {
                continue;
            }

            variables[FormulaVariables.TotalIncome] = lines.Where(x => x.ItemType == SalaryItemType.Income).Sum(x => x.Amount);
            decimal value;
            try
            {
                value = Math.Round((expression ?? throw new FormulaException(error!)).Evaluate(variables), 0, MidpointRounding.AwayFromZero);
            }
            catch (FormulaException e)
            {
                warnings.Add($"Công thức {formula.Code} không tính được: {e.Message}");
                continue;
            }

            variables[formula.Code] = value;
            int? replaced = lines.Where(x => x.ItemCode == formula.Code).Select(x => (int?)x.DisplayOrder).Min();
            _ = lines.RemoveAll(x => x.ItemCode == formula.Code);
            if (value < 0)
            {
                warnings.Add($"Công thức {formula.Code} ra số âm nên tính là 0.");
            }

            if (value > 0 || formula.Code == SalaryItemCode.Basic)
            {
                SalaryLineItemEntity line = formula.ItemType == SalaryItemType.Deduction
                    ? PayrollLineFactory.Deduction(formula.Code, formula.Name, Math.Max(0, value), replaced ?? 115, "Theo công thức")
                    : PayrollLineFactory.Income(formula.Code, formula.Name, Math.Max(0, value), replaced ?? order++, "Theo công thức");
                line.IsTaxable = formula.IsTaxable;
                lines.Add(line);
            }
        }
    }
}
