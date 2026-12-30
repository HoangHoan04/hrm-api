using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Services;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Salaries
{
    public static class PayrollIssueSeverity
    {
        /// <summary>Phải xử lý hoặc xác nhận bỏ qua mới chốt được kỳ lương.</summary>
        public const string Error = "ERROR";
        public const string Warning = "WARNING";
        public const string Info = "INFO";
    }

    public static class PayrollIssueCode
    {
        public const string NegativeNet = "NEGATIVE_NET";
        public const string SlipNotIncluded = "SLIP_NOT_INCLUDED";
        public const string MissingPayslip = "MISSING_PAYSLIP";
        public const string TimesheetChanged = "TIMESHEET_CHANGED";
        public const string NetChanged = "NET_CHANGED";
        public const string BaseSalaryChanged = "BASE_SALARY_CHANGED";
        public const string NoWorkingDays = "NO_WORKING_DAYS";
        public const string OvertimeOverLimit = "OVERTIME_OVER_LIMIT";
        public const string BelowMinimumWage = "BELOW_MINIMUM_WAGE";
        public const string MissingBankAccount = "MISSING_BANK_ACCOUNT";
        public const string PendingRequests = "PENDING_REQUESTS";
        public const string FirstPayslip = "FIRST_PAYSLIP";
    }

    public class PayrollIssueDto
    {
        public string Code { get; set; } = string.Empty;
        public string Severity { get; set; } = PayrollIssueSeverity.Warning;
        public Guid EmployeeId { get; set; }
        public string? EmployeeCode { get; set; }
        public string? EmployeeName { get; set; }
        public Guid? SalaryId { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class PayrollPeriodTotalsDto
    {
        public string PeriodCode { get; set; } = string.Empty;
        public int Employees { get; set; }
        public decimal Gross { get; set; }
        public decimal Deduction { get; set; }
        public decimal Net { get; set; }
        public decimal Overtime { get; set; }
        public decimal Insurance { get; set; }
        public decimal Pit { get; set; }
    }

    public class PayrollEmployeeComparisonDto
    {
        public Guid EmployeeId { get; set; }
        public string? EmployeeCode { get; set; }
        public string? EmployeeName { get; set; }
        public decimal? PreviousNet { get; set; }
        public decimal? CurrentNet { get; set; }
        public decimal Difference { get; set; }

        /// <summary>Phần trăm so với kỳ trước, trống khi kỳ trước không có hoặc bằng 0.</summary>
        public decimal? DifferencePercent { get; set; }

        /// <summary>Các khoản thay đổi nhiều nhất, xếp theo số tiền.</summary>
        public List<PayrollItemChangeDto> Changes { get; set; } = [];
    }

    public class PayrollItemChangeDto
    {
        public string ItemName { get; set; } = string.Empty;
        public string ItemType { get; set; } = string.Empty;
        public decimal Previous { get; set; }
        public decimal Current { get; set; }
    }

    public class PayrollReviewDto
    {
        public PayrollPeriodTotalsDto Current { get; set; } = new();
        public PayrollPeriodTotalsDto Previous { get; set; } = new();
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
        public List<PayrollIssueDto> Issues { get; set; } = [];
        public List<PayrollEmployeeComparisonDto> Employees { get; set; } = [];
    }

    public class ReviewPayrollPeriodQuery : IRequest<PayrollReviewDto>
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public Guid? CompanyId { get; set; }
        public Guid? BranchId { get; set; }

        /// <summary>Thực nhận lệch quá mức này so với kỳ trước thì cảnh báo.</summary>
        public decimal ThresholdPercent { get; set; } = 20;
    }

    public class ReviewPayrollPeriodQueryHandler(IApplicationDbContext context, IDataScopeService dataScope)
        : IRequestHandler<ReviewPayrollPeriodQuery, PayrollReviewDto>
    {
        /// <summary>Điều 107 Bộ luật Lao động 2019: làm thêm không quá 40 giờ một tháng.</summary>
        private const int MonthlyOvertimeLimitMinutes = 40 * 60;
        private const int MaxChangesPerEmployee = 5;

        public async Task<PayrollReviewDto> Handle(ReviewPayrollPeriodQuery request, CancellationToken cancellationToken)
        {
            if (request.Year < 2000 || request.Month is < 1 or > 12)
            {
                throw new BusinessException("Năm/tháng không hợp lệ.");
            }

            DateOnly start = new(request.Year, request.Month, 1);
            DateOnly end = start.AddMonths(1).AddDays(-1);
            DateOnly previousStart = start.AddMonths(-1);
            List<SalaryEntity> current = await LoadAsync(request, start, cancellationToken);
            List<SalaryEntity> previous = await LoadAsync(request, previousStart, cancellationToken);
            Dictionary<Guid, SalaryEntity> previousByEmployee = previous.ToDictionary(x => x.EmployeeId);

            IQueryable<Guid> employeeQuery = (await context.EmployeeEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted
                        && (request.CompanyId == null || x.CompanyId == request.CompanyId)
                        && (request.BranchId == null || x.BranchId == request.BranchId))
                    .ApplyOwnerDataScopeAsync(x => x.Id, context, dataScope, PermissionCodes.PayrollSalaryView, cancellationToken))
                .Select(x => x.Id);
            List<Guid> paidIds = current.Concat(previous).Select(x => x.EmployeeId).Distinct().ToList();
            var employees = await context.EmployeeEntities.AsNoTracking()
                .Where(x => paidIds.Contains(x.Id) || employeeQuery.Contains(x.Id))
                .Select(x => new
                {
                    x.Id,
                    x.Code,
                    Name = x.FullName ?? x.LastName + " " + x.FirstName,
                    x.BankAccountNumber,
                    WageRegion = x.Branch == null ? null : x.Branch.MinimumWageRegion,
                })
                .ToDictionaryAsync(x => x.Id, cancellationToken);
            List<Guid> ids = [.. employees.Keys];

            Dictionary<Guid, TimekeepingSummaryEntity> summaries = (await context.TimekeepingSummaryEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.Year == request.Year && x.Month == request.Month && ids.Contains(x.EmployeeId))
                    .ToListAsync(cancellationToken))
                .GroupBy(x => x.EmployeeId)
                .ToDictionary(x => x.Key, x => x.First());
            Dictionary<Guid, DateTime> lastTimesheetChange = await context.TimekeepingEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && ids.Contains(x.EmployeeId) && x.WorkDate >= start && x.WorkDate <= end)
                .GroupBy(x => x.EmployeeId)
                .Select(x => new { x.Key, At = x.Max(t => t.UpdatedAt ?? t.CreatedAt) })
                .ToDictionaryAsync(x => x.Key, x => x.At, cancellationToken);

            var slips = await context.AdvanceEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && ids.Contains(x.EmployeeId) && x.DeductYear == request.Year && x.DeductMonth == request.Month
                    && x.Status == SlipStatus.Approved)
                .Select(x => new { x.EmployeeId, Code = SalaryItemCode.Advance, x.Amount })
                .Concat(context.DeductionSlipEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && ids.Contains(x.EmployeeId) && x.ApplyYear == request.Year && x.ApplyMonth == request.Month
                        && x.Status == SlipStatus.Approved)
                    .Select(x => new { x.EmployeeId, Code = SalaryItemCode.OtherDeduction, x.Amount }))
                .Concat(context.CashAdditionSlipEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && ids.Contains(x.EmployeeId) && x.ApplyYear == request.Year && x.ApplyMonth == request.Month
                        && x.Status == SlipStatus.Approved)
                    .Select(x => new { x.EmployeeId, Code = SalaryItemCode.Bonus, x.Amount }))
                .ToListAsync(cancellationToken);

            Dictionary<Guid, int> pending = (await context.RegisterDayOffEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.Status == DayOffStatus.PENDING && ids.Contains(x.EmployeeId) && x.FromDate <= end && x.ToDate >= start)
                    .Select(x => x.EmployeeId)
                    .Concat(context.OvertimeRequestEntities.AsNoTracking()
                        .Where(x => !x.IsDeleted && x.Status == OvertimeRequestStatus.Submitted && ids.Contains(x.EmployeeId) && x.WorkDate >= start && x.WorkDate <= end)
                        .Select(x => x.EmployeeId))
                    .Concat(context.AttendanceComplaintEntities.AsNoTracking()
                        .Where(x => !x.IsDeleted && x.Status == AttendanceComplaintStatus.PENDING && ids.Contains(x.EmployeeId) && x.WorkDate >= start && x.WorkDate <= end)
                        .Select(x => x.EmployeeId))
                    .ToListAsync(cancellationToken))
                .GroupBy(x => x)
                .ToDictionary(x => x.Key, x => x.Count());

            PayrollReviewDto result = new() { Current = Totals(start, current), Previous = Totals(previousStart, previous) };
            void Report(string code, string severity, Guid employeeId, Guid? salaryId, string message)
            {
                var employee = employees.GetValueOrDefault(employeeId);
                result.Issues.Add(new PayrollIssueDto
                {
                    Code = code,
                    Severity = severity,
                    EmployeeId = employeeId,
                    EmployeeCode = employee?.Code,
                    EmployeeName = employee?.Name,
                    SalaryId = salaryId,
                    Message = message,
                });
            }

            foreach (SalaryEntity salary in current)
            {
                Guid employeeId = salary.EmployeeId;
                SalaryEntity? before = previousByEmployee.GetValueOrDefault(employeeId);
                result.Employees.Add(Compare(employeeId, before, salary));
                TimekeepingSummaryEntity? summary = summaries.GetValueOrDefault(employeeId);
                DateTime computedAt = salary.UpdatedAt ?? salary.CreatedAt;
                bool isOpen = salary.Status is SalaryStatus.Draft or SalaryStatus.Processing;

                if (salary.NetSalary < 0)
                {
                    Report(PayrollIssueCode.NegativeNet, PayrollIssueSeverity.Error, employeeId, salary.Id,
                        $"Thực nhận âm {Money(salary.NetSalary)}: khấu trừ nhiều hơn thu nhập.");
                }

                foreach (var slip in slips.Where(x => x.EmployeeId == employeeId).GroupBy(x => x.Code))
                {
                    decimal amount = slip.Sum(x => x.Amount);
                    if (!SalaryApproval.Covers(salary, slip.Key, amount))
                    {
                        Report(PayrollIssueCode.SlipNotIncluded, PayrollIssueSeverity.Error, employeeId, salary.Id,
                            $"{SlipName(slip.Key)} đã duyệt {Money(amount)} chưa nằm trong phiếu lương. Hãy chạy lại lương.");
                    }
                }

                if (isOpen && ((lastTimesheetChange.TryGetValue(employeeId, out DateTime changedAt) && changedAt > computedAt)
                    || (summary != null && (summary.UpdatedAt ?? summary.CreatedAt) > computedAt)))
                {
                    Report(PayrollIssueCode.TimesheetChanged, PayrollIssueSeverity.Error, employeeId, salary.Id,
                        "Bảng công đã đổi sau lúc tính lương. Hãy tổng hợp công rồi chạy lại lương.");
                }

                if (pending.TryGetValue(employeeId, out int count))
                {
                    Report(PayrollIssueCode.PendingRequests, PayrollIssueSeverity.Warning, employeeId, salary.Id,
                        $"Còn {count} đơn nghỉ, tăng ca hoặc khiếu nại công chờ duyệt trong kỳ.");
                }

                if (salary.ActualWorkingDays is 0)
                {
                    Report(PayrollIssueCode.NoWorkingDays, PayrollIssueSeverity.Warning, employeeId, salary.Id, "Không có ngày công hưởng lương nào.");
                }

                if (summary?.TotalOtMinutes > MonthlyOvertimeLimitMinutes)
                {
                    Report(PayrollIssueCode.OvertimeOverLimit, PayrollIssueSeverity.Warning, employeeId, salary.Id,
                        $"Tăng ca {summary.TotalOtMinutes / 60m:0.#} giờ, quá mức 40 giờ một tháng.");
                }

                decimal minimumWage = VietnamMinimumWage.Monthly(request.Year, request.Month, employees.GetValueOrDefault(employeeId)?.WageRegion);
                if (salary.InsuranceSalary is > 0 && salary.InsuranceSalary < minimumWage)
                {
                    Report(PayrollIssueCode.BelowMinimumWage, PayrollIssueSeverity.Warning, employeeId, salary.Id,
                        $"Lương cơ bản {Money(salary.InsuranceSalary.Value)} thấp hơn lương tối thiểu vùng {Money(minimumWage)}.");
                }

                if (string.IsNullOrWhiteSpace(employees.GetValueOrDefault(employeeId)?.BankAccountNumber))
                {
                    Report(PayrollIssueCode.MissingBankAccount, PayrollIssueSeverity.Warning, employeeId, salary.Id, "Chưa khai số tài khoản ngân hàng.");
                }

                if (before == null)
                {
                    if (previous.Count > 0)
                    {
                        Report(PayrollIssueCode.FirstPayslip, PayrollIssueSeverity.Info, employeeId, salary.Id, "Kỳ trước không có phiếu lương.");
                    }

                    continue;
                }

                if (before.InsuranceSalary.HasValue && salary.InsuranceSalary.HasValue && before.InsuranceSalary != salary.InsuranceSalary)
                {
                    Report(PayrollIssueCode.BaseSalaryChanged, PayrollIssueSeverity.Info, employeeId, salary.Id,
                        $"Lương cơ bản đổi từ {Money(before.InsuranceSalary.Value)} thành {Money(salary.InsuranceSalary.Value)}.");
                }

                decimal? percent = Percent(before.NetSalary, salary.NetSalary);
                if (Math.Abs(percent ?? 0) > request.ThresholdPercent)
                {
                    Report(PayrollIssueCode.NetChanged, PayrollIssueSeverity.Warning, employeeId, salary.Id,
                        $"Thực nhận {(percent > 0 ? "tăng" : "giảm")} {Math.Abs(percent!.Value):0.#}% so với kỳ trước, từ {Money(before.NetSalary)} thành {Money(salary.NetSalary)}.");
                }
            }

            HashSet<Guid> withPayslip = current.Select(x => x.EmployeeId).ToHashSet();
            foreach (TimekeepingSummaryEntity summary in summaries.Values.Where(x => x.PaidDays > 0 && !withPayslip.Contains(x.EmployeeId)))
            {
                Report(PayrollIssueCode.MissingPayslip, PayrollIssueSeverity.Error, summary.EmployeeId, null,
                    $"Có {summary.PaidDays:0.##} ngày công hưởng lương nhưng chưa có phiếu lương.");
            }

            foreach (SalaryEntity gone in previous.Where(x => !withPayslip.Contains(x.EmployeeId)))
            {
                result.Employees.Add(Compare(gone.EmployeeId, gone, null));
                if (!summaries.TryGetValue(gone.EmployeeId, out TimekeepingSummaryEntity? summary) || summary.PaidDays <= 0)
                {
                    Report(PayrollIssueCode.MissingPayslip, PayrollIssueSeverity.Warning, gone.EmployeeId, null,
                        "Kỳ trước có phiếu lương, kỳ này không có công và không có phiếu.");
                }
            }

            foreach (PayrollEmployeeComparisonDto row in result.Employees)
            {
                var employee = employees.GetValueOrDefault(row.EmployeeId);
                (row.EmployeeCode, row.EmployeeName) = (employee?.Code, employee?.Name);
            }

            result.Employees = [.. result.Employees.OrderByDescending(x => Math.Abs(x.Difference)).ThenBy(x => x.EmployeeCode)];
            result.Issues = [.. result.Issues
                .OrderBy(x => x.Severity == PayrollIssueSeverity.Error ? 0 : x.Severity == PayrollIssueSeverity.Warning ? 1 : 2)
                .ThenBy(x => x.EmployeeCode)];
            result.ErrorCount = result.Issues.Count(x => x.Severity == PayrollIssueSeverity.Error);
            result.WarningCount = result.Issues.Count(x => x.Severity == PayrollIssueSeverity.Warning);
            return result;
        }

        private async Task<List<SalaryEntity>> LoadAsync(ReviewPayrollPeriodQuery request, DateOnly period, CancellationToken cancellationToken)
        {
            IQueryable<SalaryEntity> query = await context.SalaryEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.Year == period.Year && x.Month == period.Month && x.Status != SalaryStatus.Cancelled
                    && (request.CompanyId == null || x.CompanyId == request.CompanyId)
                    && (request.BranchId == null || x.BranchId == request.BranchId))
                .ApplyOwnerDataScopeAsync(x => x.EmployeeId, context, dataScope, PermissionCodes.PayrollSalaryView, cancellationToken);
            return await query.Include(x => x.LineItems.Where(i => !i.IsDeleted)).ToListAsync(cancellationToken);
        }

        private static PayrollPeriodTotalsDto Totals(DateOnly period, List<SalaryEntity> salaries)
        {
            decimal Sum(params string[] codes) => salaries.SelectMany(x => x.LineItems).Where(x => codes.Contains(x.ItemCode)).Sum(x => x.Amount);
            return new PayrollPeriodTotalsDto
            {
                PeriodCode = $"{period.Year:D4}-{period.Month:D2}",
                Employees = salaries.Count,
                Gross = salaries.Sum(x => x.GrossSalary),
                Deduction = salaries.Sum(x => x.TotalDeduction),
                Net = salaries.Sum(x => x.NetSalary),
                Overtime = Sum(SalaryItemCode.Overtime, SalaryItemCode.Night),
                Insurance = Sum(SalaryItemCode.Bhxh, SalaryItemCode.Bhyt, SalaryItemCode.Bhtn),
                Pit = Sum(SalaryItemCode.Pit),
            };
        }

        private static PayrollEmployeeComparisonDto Compare(Guid employeeId, SalaryEntity? before, SalaryEntity? after)
        {
            Dictionary<(string Type, string Name), decimal> old = Group(before);
            Dictionary<(string Type, string Name), decimal> now = Group(after);
            return new PayrollEmployeeComparisonDto
            {
                EmployeeId = employeeId,
                PreviousNet = before?.NetSalary,
                CurrentNet = after?.NetSalary,
                Difference = (after?.NetSalary ?? 0) - (before?.NetSalary ?? 0),
                DifferencePercent = before == null || after == null ? null : Percent(before.NetSalary, after.NetSalary),
                Changes = before == null || after == null ? [] : [.. old.Keys.Union(now.Keys)
                    .Select(x => new PayrollItemChangeDto
                    {
                        ItemType = x.Type,
                        ItemName = x.Name,
                        Previous = old.GetValueOrDefault(x),
                        Current = now.GetValueOrDefault(x),
                    })
                    .Where(x => x.Previous != x.Current)
                    .OrderByDescending(x => Math.Abs(x.Current - x.Previous))
                    .Take(MaxChangesPerEmployee)],
            };
        }

        private static Dictionary<(string Type, string Name), decimal> Group(SalaryEntity? salary)
            => (salary?.LineItems ?? []).GroupBy(x => (x.ItemType, x.ItemName)).ToDictionary(x => x.Key, x => x.Sum(i => i.Amount));

        private static decimal? Percent(decimal before, decimal after)
            => before <= 0 ? null : Math.Round((after - before) * 100m / before, 1, MidpointRounding.AwayFromZero);

        private static string SlipName(string code) => code switch
        {
            SalaryItemCode.Advance => "Phiếu tạm ứng",
            SalaryItemCode.Bonus => "Phiếu cộng tiền",
            _ => "Phiếu khấu trừ",
        };

        private static string Money(decimal value) => $"{PayslipHtml.Money(value)} đ";
    }
}
