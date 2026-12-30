using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.DTOs.Notification;
using HrmApi.Application.DTOs.Salary;
using HrmApi.Application.Features.VariablePay;
using HrmApi.Application.Mappings;
using HrmApi.Domain.Entities.Contract;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Entities.Settings;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Salaries.Commands
{
    public class PayrollRunRequest
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public Guid? CompanyId { get; set; }
        public Guid? BranchId { get; set; }
        public Guid? SalaryConfigId { get; set; }
        public List<Guid>? EmployeeIds { get; set; }
        public bool OverwriteDrafts { get; set; } = true;
        public bool IncludeDefaultAllowances { get; set; } = true;
        public bool ComputePit { get; set; } = true;
        public decimal OvertimeRateMultiplier { get; set; } = 1.5m;
        public decimal DayOffOvertimeRate { get; set; } = 2m;
        public decimal HolidayOvertimeRate { get; set; } = 3m;

        /// <summary>Phần trả thêm cho mỗi giờ làm đêm.</summary>
        public decimal NightRate { get; set; } = 0.3m;

        /// <summary>Phần trả thêm nữa khi giờ đêm là giờ tăng ca.</summary>
        public decimal NightOvertimeRate { get; set; } = 0.2m;

        /// <summary>Công thức đang chạy thử, chưa lưu.</summary>
        internal SalaryFormulaEntity? DraftFormula { get; set; }

        /// <summary>Chạy thử thì tính cả khi kỳ đó đã có phiếu duyệt.</summary>
        internal bool IgnoreExisting { get; set; }
    }

    public class PayrollPreviewItemDto
    {
        public Guid EmployeeId { get; set; }
        public string? EmployeeCode { get; set; }
        public string? EmployeeName { get; set; }
        public Guid? ExistingSalaryId { get; set; }
        public string? ExistingStatus { get; set; }
        public bool CanCreate { get; set; }
        public string? SkipReason { get; set; }
        public decimal BasicSalaryFull { get; set; }
        public decimal BasicSalaryPaid { get; set; }
        public decimal? StandardWorkingDays { get; set; }
        public decimal? ActualWorkingDays { get; set; }
        public decimal PaidLeaveDays { get; set; }
        public decimal HolidayDays { get; set; }
        public Guid? SalaryConfigId { get; set; }
        public int TotalOtMinutes { get; set; }
        public int TotalNightMinutes { get; set; }
        public decimal GrossSalary { get; set; }
        public decimal TotalDeduction { get; set; }
        public decimal NetSalary { get; set; }
        public decimal PitAmount { get; set; }
        public decimal InsuranceBase { get; set; }
        public List<string> Warnings { get; set; } = [];
        internal Dictionary<string, decimal> Variables { get; set; } = [];
        public List<SalaryLineItemDto> LineItems { get; set; } = [];
    }

    public class PayrollPreviewResultDto
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public string PeriodCode { get; set; } = string.Empty;
        public int TotalEmployees { get; set; }
        public int ReadyCount { get; set; }
        public int SkippedCount { get; set; }
        public decimal TotalGross { get; set; }
        public decimal TotalNet { get; set; }
        public List<PayrollPreviewItemDto> Items { get; set; } = [];
    }

    public class PayrollRunResultDto
    {
        public int CreatedOrUpdated { get; set; }
        public int Skipped { get; set; }
        public List<Guid> SalaryIds { get; set; } = [];
        public List<string> Warnings { get; set; } = [];
    }

    public class PreviewPayrollRunQuery : PayrollRunRequest, IRequest<PayrollPreviewResultDto> { }

    public class PreviewPayrollRunQueryHandler : IRequestHandler<PreviewPayrollRunQuery, PayrollPreviewResultDto>
    {
        private readonly IApplicationDbContext _context;
        public PreviewPayrollRunQueryHandler(IApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<PayrollPreviewResultDto> Handle(PreviewPayrollRunQuery request, CancellationToken cancellationToken)
        {
            PayrollRunEngine engine = new(_context);
            return await engine.PreviewAsync(request, cancellationToken);
        }
    }

    public class RunPayrollCommand : PayrollRunRequest, IRequest<PayrollRunResultDto> { }

    public class RunPayrollCommandHandler : IRequestHandler<RunPayrollCommand, PayrollRunResultDto>
    {
        private readonly IApplicationDbContext _context;
        private readonly IActionLogService _actionLog;
        private readonly ICurrentUserService _currentUser;

        public RunPayrollCommandHandler(
            IApplicationDbContext context,
            IActionLogService actionLog,
            ICurrentUserService currentUser)
        {
            _context = context;
            _actionLog = actionLog;
            _currentUser = currentUser;
        }

        public async Task<PayrollRunResultDto> Handle(RunPayrollCommand request, CancellationToken cancellationToken)
        {
            PayrollRunEngine engine = new(_context);
            PayrollPreviewResultDto preview = await engine.PreviewAsync(request, cancellationToken);
            PayrollRunResultDto result = new();

            foreach (PayrollPreviewItemDto item in preview.Items.Where(x => x.CanCreate))
            {
                if (item.ExistingSalaryId.HasValue)
                {
                    if (!request.OverwriteDrafts)
                    {
                        result.Skipped++;
                        result.Warnings.Add($"{item.EmployeeCode}: đã có phiếu, bỏ qua.");
                        continue;
                    }

                    SalaryEntity? existing = await _context.SalaryEntities
                        .Include(x => x.LineItems)
                        .FirstOrDefaultAsync(x => x.Id == item.ExistingSalaryId.Value && !x.IsDeleted, cancellationToken);
                    if (existing == null || existing.Status is not (SalaryStatus.Draft or SalaryStatus.Processing or SalaryStatus.Cancelled))
                    {
                        result.Skipped++;
                        result.Warnings.Add($"{item.EmployeeCode}: phiếu không còn là bản nháp.");
                        continue;
                    }

                    ApplyPreviewToEntity(existing, item, preview.PeriodCode, request);
                    foreach (SalaryLineItemEntity? old in existing.LineItems.Where(x => !x.IsDeleted).ToList())
                    {
                        old.IsDeleted = true;
                        old.UpdatedAt = DateTime.UtcNow;
                    }
                    foreach (SalaryLineItemEntity line in BuildEntitiesFromDto(item.LineItems))
                    {
                        // Khóa đã có sẵn nên phải Add tường minh, nếu không EF hiểu nhầm là sửa dòng cũ và báo lỗi
                        line.SalaryId = existing.Id;
                        _ = _context.SalaryLineItemEntities.Add(line);
                    }

                    SalaryMapper.RecalculateTotals(existing);
                    existing.UpdatedAt = DateTime.UtcNow;
                    existing.UpdatedBy = _currentUser.UserId;
                    result.SalaryIds.Add(existing.Id);
                    result.CreatedOrUpdated++;
                }
                else
                {
                    EmployeeEntity employee = await _context.EmployeeEntities.AsNoTracking()
                        .FirstAsync(x => x.Id == item.EmployeeId, cancellationToken);
                    SalaryEntity entity = new()
                    {
                        EmployeeId = item.EmployeeId,
                        Year = request.Year,
                        Month = request.Month,
                        PeriodCode = preview.PeriodCode,
                        Status = SalaryStatus.Draft,
                        CompanyId = employee.CompanyId,
                        BranchId = employee.BranchId,
                        DepartmentId = employee.DepartmentId,
                        PositionId = employee.PositionId,
                        Currency = "VND",
                        CreatedAt = DateTime.UtcNow,
                        CreatedBy = _currentUser.UserId ?? Guid.Empty,
                        IsDeleted = false,
                        LineItems = BuildEntitiesFromDto(item.LineItems),
                    };
                    ApplyPreviewToEntity(entity, item, preview.PeriodCode, request);
                    SalaryMapper.RecalculateTotals(entity);
                    _ = _context.SalaryEntities.Add(entity);
                    _ = await _context.SaveChangesAsync(cancellationToken);
                    result.SalaryIds.Add(entity.Id);
                    result.CreatedOrUpdated++;
                }
            }

            result.Warnings.AddRange(preview.Items
                .Where(x => x.CanCreate)
                .SelectMany(x => x.Warnings.Select(w => $"{x.EmployeeCode}: {w}")));
            result.Skipped += preview.SkippedCount;
            _ = await _context.SaveChangesAsync(cancellationToken);

            await _actionLog.LogActionAsync(
                ActionType.CREATE,
                "SalaryEntity",
                null,
                null,
                new { request.Year, request.Month, result.CreatedOrUpdated, result.Skipped },
                $"Chạy lương kỳ {preview.PeriodCode}");

            return result;
        }

        private static void ApplyPreviewToEntity(
            SalaryEntity entity,
            PayrollPreviewItemDto item,
            string periodCode,
            PayrollRunRequest request)
        {
            entity.PeriodCode = periodCode;
            entity.Year = request.Year;
            entity.Month = request.Month;
            entity.Status = SalaryStatus.Draft;
            entity.ApprovedDate = null;
            entity.ApprovedBy = null;
            entity.PayslipEmailedAt = null;
            entity.StandardWorkingDays = item.StandardWorkingDays;
            entity.ActualWorkingDays = item.ActualWorkingDays;
            entity.BasicSalary = item.BasicSalaryPaid;
            entity.InsuranceSalary = item.InsuranceBase;
            entity.Note = string.IsNullOrWhiteSpace(item.SkipReason)
                ? $"Tính từ tổng hợp công {periodCode}"
                : item.SkipReason;
            entity.SalaryConfigId = item.SalaryConfigId;
        }

        private static List<SalaryLineItemEntity> BuildEntitiesFromDto(List<SalaryLineItemDto> lines)
        {
            return lines.Select((l, i) => new SalaryLineItemEntity
            {
                ItemType = l.ItemType,
                ItemCode = l.ItemCode,
                ItemName = l.ItemName,
                Amount = l.Amount,
                DisplayOrder = l.DisplayOrder > 0 ? l.DisplayOrder : i + 1,
                IsTaxable = l.IsTaxable,
                Note = l.Note,
                IsDeleted = false,
                CreatedAt = DateTime.UtcNow,
            }).ToList();
        }
    }

    public class FinalizePayrollPeriodCommand : IRequest<int>
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public Guid? CompanyId { get; set; }
        public Guid? BranchId { get; set; }

        /// <summary>Đã xem các lỗi khi rà kỳ lương và vẫn muốn chốt.</summary>
        public bool IgnoreIssues { get; set; }
    }

    public class FinalizePayrollPeriodCommandHandler : IRequestHandler<FinalizePayrollPeriodCommand, int>
    {
        private readonly IApplicationDbContext _context;
        private readonly IActionLogService _actionLog;
        private readonly ICurrentUserService _currentUser;
        private readonly IWebhookDeliveryService _webhooks;
        private readonly IMediator _mediator;
        private readonly INotificationService _notifications;

        public FinalizePayrollPeriodCommandHandler(
            IApplicationDbContext context,
            IActionLogService actionLog,
            ICurrentUserService currentUser,
            IWebhookDeliveryService webhooks,
            INotificationService notifications,
            IMediator mediator)
        {
            _mediator = mediator;
            _context = context;
            _actionLog = actionLog;
            _currentUser = currentUser;
            _webhooks = webhooks;
            _notifications = notifications;
        }

        public async Task<int> Handle(FinalizePayrollPeriodCommand request, CancellationToken cancellationToken)
        {
            if (request.Year < 2000 || request.Month is < 1 or > 12)
            {
                throw new BusinessException("Năm/tháng không hợp lệ.");
            }

            IQueryable<SalaryEntity> query = _context.SalaryEntities
                .Include(x => x.LineItems)
                .Where(x => !x.IsDeleted
                    && x.Year == request.Year
                    && x.Month == request.Month
                    && (x.Status == SalaryStatus.Draft || x.Status == SalaryStatus.Processing));

            if (request.CompanyId.HasValue && request.CompanyId != Guid.Empty)
            {
                query = query.Where(x => x.CompanyId == request.CompanyId);
            }

            if (request.BranchId.HasValue && request.BranchId != Guid.Empty)
            {
                query = query.Where(x => x.BranchId == request.BranchId);
            }

            List<SalaryEntity> salaries = await query.ToListAsync(cancellationToken);
            if (salaries.Count == 0)
            {
                throw new BusinessException("Không có phiếu nháp để chốt.");
            }

            if (!request.IgnoreIssues)
            {
                PayrollReviewDto review = await _mediator.Send(new ReviewPayrollPeriodQuery
                {
                    Year = request.Year,
                    Month = request.Month,
                    CompanyId = request.CompanyId,
                    BranchId = request.BranchId,
                }, cancellationToken);
                if (review.ErrorCount > 0)
                {
                    PayrollIssueDto first = review.Issues[0];
                    throw new BusinessException(
                        $"Kỳ lương còn {review.ErrorCount} lỗi cần xử lý trước khi chốt, ví dụ {first.EmployeeCode}: {first.Message}");
                }
            }

            string actor = _currentUser.UserId?.ToString() ?? "system";
            DateTime now = DateTime.UtcNow;
            foreach (SalaryEntity salary in salaries)
            {
                salary.Status = SalaryStatus.Approved;
                salary.ApprovedDate = now;
                salary.ApprovedBy = actor;
                salary.UpdatedAt = now;
                salary.UpdatedBy = _currentUser.UserId;
            }

            await SalaryApproval.ApplySlipsAsync(_context, salaries, cancellationToken);
            _ = await _context.SaveChangesAsync(cancellationToken);

            await _actionLog.LogActionAsync(
                ActionType.APPROVE,
                "SalaryEntity",
                null,
                null,
                new { request.Year, request.Month, salaries.Count },
                $"Chốt kỳ lương {request.Year:D4}-{request.Month:D2}");

            await _webhooks.PublishAsync(
                WebhookEventTypes.PayrollPeriodFinalized,
                new
                {
                    year = request.Year,
                    month = request.Month,
                    companyId = request.CompanyId,
                    branchId = request.BranchId,
                    count = salaries.Count,
                    salaryIds = salaries.Select(x => x.Id).ToList(),
                },
                cancellationToken);

            await SalaryApproval.NotifyAsync(_context, _notifications, salaries, _currentUser.UserId, cancellationToken);
            return salaries.Count;
        }
    }

    internal sealed class PayrollRunEngine
    {
        private readonly IApplicationDbContext _context;

        public PayrollRunEngine(IApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<PayrollPreviewResultDto> PreviewAsync(PayrollRunRequest request, CancellationToken ct)
        {
            if (request.Year < 2000 || request.Month is < 1 or > 12)
            {
                throw new BusinessException("Năm/tháng không hợp lệ.");
            }

            string periodCode = $"{request.Year:D4}-{request.Month:D2}";
            DateOnly periodEnd = new(request.Year, request.Month, DateTime.DaysInMonth(request.Year, request.Month));
            DateTime periodEndDt = periodEnd.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
            DateTime periodStartDt = new(request.Year, request.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            IQueryable<TimekeepingSummaryEntity> summariesQuery = _context.TimekeepingSummaryEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.Year == request.Year && x.Month == request.Month);
            if (request.CompanyId.HasValue && request.CompanyId != Guid.Empty)
            {
                summariesQuery = summariesQuery.Where(x => x.CompanyId == request.CompanyId);
            }

            if (request.BranchId.HasValue && request.BranchId != Guid.Empty)
            {
                summariesQuery = summariesQuery.Where(x => x.BranchId == request.BranchId);
            }

            if (request.EmployeeIds is { Count: > 0 })
            {
                summariesQuery = summariesQuery.Where(x => request.EmployeeIds.Contains(x.EmployeeId));
            }

            List<TimekeepingSummaryEntity> summaries = await summariesQuery.ToListAsync(ct);
            if (summaries.Count == 0)
            {
                throw new BusinessException("Chưa có tổng hợp công của kỳ này. Hãy chạy Tổng hợp công trước.");
            }

            List<Guid> empIds = summaries.Select(x => x.EmployeeId).Distinct().ToList();
            Dictionary<Guid, EmployeeEntity> employees = await _context.EmployeeEntities.AsNoTracking()
                .Where(x => empIds.Contains(x.Id) && !x.IsDeleted)
                .ToDictionaryAsync(x => x.Id, ct);

            Dictionary<Guid, SalaryEntity> existingSalaries = await _context.SalaryEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.Year == request.Year && x.Month == request.Month && empIds.Contains(x.EmployeeId))
                .ToDictionaryAsync(x => x.EmployeeId, ct);

            List<EmployeeSalaryHistoryEntity> salaryHistories = await _context.EmployeeSalaryHistoryEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && empIds.Contains(x.EmployeeId) && x.EffectiveDate <= periodEndDt)
                .OrderByDescending(x => x.EffectiveDate)
                .ToListAsync(ct);
            Dictionary<Guid, EmployeeSalaryHistoryEntity> historyMap = salaryHistories
                .GroupBy(x => x.EmployeeId)
                .ToDictionary(g => g.Key, g => g.First());

            List<ContractEntity> contracts = await _context.ContractEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && empIds.Contains(x.EmployeeId)
                    && x.StartDate <= periodEndDt
                    && (x.EndDate == null || x.EndDate >= periodStartDt)
                    && (x.TerminationDate == null || x.TerminationDate >= periodStartDt)
                    && x.Status != ContractStatus.Draft && x.Status != ContractStatus.PendingSign)
                .OrderByDescending(x => x.StartDate)
                .ToListAsync(ct);
            Dictionary<Guid, ContractEntity> contractMap = contracts
                .GroupBy(x => x.EmployeeId)
                .ToDictionary(g => g.Key, g => g.First());

            Dictionary<Guid, int> dependentCounts = await _context.EmployeeDependentEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && empIds.Contains(x.EmployeeId)
                    && (x.DependentToDate == null || x.DependentToDate >= periodEndDt)
                    && (x.DependentFromDate == null || x.DependentFromDate <= periodEndDt))
                .GroupBy(x => x.EmployeeId)
                .Select(g => new { EmployeeId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.EmployeeId, x => x.Count, ct);

            List<AdvanceEntity> advances = await _context.AdvanceEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && empIds.Contains(x.EmployeeId)
                    && x.DeductYear == request.Year && x.DeductMonth == request.Month
                    && (x.Status == SlipStatus.Approved || x.Status == SlipStatus.Applied))
                .ToListAsync(ct);

            List<DeductionSlipEntity> deductions = await _context.DeductionSlipEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && empIds.Contains(x.EmployeeId)
                    && x.ApplyYear == request.Year && x.ApplyMonth == request.Month
                    && (x.Status == SlipStatus.Approved || x.Status == SlipStatus.Applied))
                .ToListAsync(ct);

            List<CashAdditionSlipEntity> additions = await _context.CashAdditionSlipEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && empIds.Contains(x.EmployeeId)
                    && x.ApplyYear == request.Year && x.ApplyMonth == request.Month
                    && (x.Status == SlipStatus.Approved || x.Status == SlipStatus.Applied))
                .ToListAsync(ct);

            List<ExpenseClaimEntity> expenses = await _context.ExpenseClaimEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.PayWithSalary && empIds.Contains(x.EmployeeId)
                    // Đơn duyệt sau khi đã tính lương kỳ trước thì trả ở kỳ này
                    && ((x.Status == ExpenseClaimStatus.Approved && (x.PayYear < request.Year || (x.PayYear == request.Year && x.PayMonth <= request.Month)))
                        || (x.Status == ExpenseClaimStatus.Paid && x.PayYear == request.Year && x.PayMonth == request.Month)))
                .ToListAsync(ct);

            LegalRateConfigEntity? legal = await _context.LegalRateConfigEntities.AsNoTracking()
                .FirstOrDefaultAsync(x => !x.IsDeleted && x.Year == request.Year, ct);
            decimal personalDeduction = legal?.PersonalDeduction > 0
                ? legal.PersonalDeduction
                : VietnamPitCalculator.DefaultPersonalDeduction(request.Year);
            decimal dependentDeduction = legal?.DependentDeduction > 0
                ? legal.DependentDeduction
                : VietnamPitCalculator.DefaultDependentDeduction(request.Year);

            SalaryConfigEntity? defaultConfig = null;
            if (request.SalaryConfigId.HasValue)
            {
                defaultConfig = await _context.SalaryConfigEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == request.SalaryConfigId && !x.IsDeleted && x.IsActive, ct)
                    ?? throw new BusinessException("Cấu hình lương không hợp lệ.");
            }

            List<Guid> branchIds = employees.Values.Where(e => e.BranchId.HasValue).Select(e => e.BranchId!.Value).Distinct().ToList();
            Dictionary<Guid, (string GroupSalary, int? WageRegion)> branches = branchIds.Count == 0
                ? []
                : await _context.BranchEntities.AsNoTracking()
                    .Where(x => branchIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => (x.GroupSalary, x.MinimumWageRegion), ct);

            List<Guid> companyIds = employees.Values.Where(e => e.CompanyId.HasValue).Select(e => e.CompanyId!.Value).Distinct().ToList();
            List<SalaryConfigEntity> configs = await _context.SalaryConfigEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.IsActive
                    && (x.CompanyId == null || companyIds.Contains(x.CompanyId.Value)))
                .ToListAsync(ct);

            List<AllowanceEntity> allowances = [];
            if (request.IncludeDefaultAllowances)
            {
                allowances = await _context.AllowanceEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.IsActive
                        && x.DefaultAmount > 0
                        && (x.CompanyId == null || (request.CompanyId.HasValue && x.CompanyId == request.CompanyId)
                            || companyIds.Contains(x.CompanyId.Value)))
                    .OrderBy(x => x.DisplayOrder)
                    .ToListAsync(ct);
            }

            PayrollVariablePay variablePay = await PayrollVariablePay.LoadAsync(_context, empIds, request.Year, request.Month, request.DraftFormula, ct);

            PayrollPreviewResultDto result = new()
            {
                Year = request.Year,
                Month = request.Month,
                PeriodCode = periodCode,
            };

            foreach (TimekeepingSummaryEntity summary in summaries)
            {
                if (!employees.TryGetValue(summary.EmployeeId, out EmployeeEntity? emp))
                {
                    continue;
                }

                PayrollPreviewItemDto item = new()
                {
                    EmployeeId = emp.Id,
                    EmployeeCode = emp.Code,
                    EmployeeName = emp.FullName ?? $"{emp.LastName} {emp.FirstName}".Trim(),
                    ActualWorkingDays = summary.PaidDays,
                    PaidLeaveDays = summary.PaidLeaveDays,
                    HolidayDays = summary.HolidayDays,
                    TotalOtMinutes = summary.TotalOtMinutes,
                    TotalNightMinutes = summary.TotalNightMinutes,
                };

                if (existingSalaries.TryGetValue(emp.Id, out SalaryEntity? existing))
                {
                    item.ExistingSalaryId = existing.Id;
                    item.ExistingStatus = existing.Status;
                    // Phiếu đã hủy được tính lại trên chính phiếu đó, vì mỗi người mỗi kỳ chỉ có một phiếu
                    if (!request.IgnoreExisting && existing.Status is not (SalaryStatus.Draft or SalaryStatus.Processing or SalaryStatus.Cancelled))
                    {
                        item.CanCreate = false;
                        item.SkipReason = $"Đã có phiếu {existing.Status}";
                        result.Items.Add(item);
                        result.SkippedCount++;
                        continue;
                    }
                }

                decimal basicFull = 0;
                if (historyMap.TryGetValue(emp.Id, out EmployeeSalaryHistoryEntity? hist))
                {
                    basicFull = hist.NewBasicSalary;
                }
                else if (contractMap.TryGetValue(emp.Id, out ContractEntity? contract))
                {
                    basicFull = contract.BasicSalary ?? 0;
                }

                if (basicFull <= 0 && !variablePay.HasPay(emp.Id))
                {
                    item.CanCreate = false;
                    item.SkipReason = "Chưa có lương cơ bản trong lịch sử lương hoặc hợp đồng";
                    result.Items.Add(item);
                    result.SkippedCount++;
                    continue;
                }

                item.BasicSalaryFull = basicFull;

                SalaryConfigEntity? config = defaultConfig;
                (string? groupCode, int? wageRegion) = emp.BranchId.HasValue ? branches.GetValueOrDefault(emp.BranchId.Value) : default;
                if (config == null && !string.IsNullOrWhiteSpace(groupCode))
                {
                    config = configs.FirstOrDefault(c =>
                        c.Code.Equals(groupCode, StringComparison.OrdinalIgnoreCase)
                        && (c.CompanyId == null || c.CompanyId == emp.CompanyId));
                }
                config ??= configs.FirstOrDefault(c => c.CompanyId == emp.CompanyId)
                    ?? configs.FirstOrDefault(c => c.CompanyId == null);

                decimal minimumWage = VietnamMinimumWage.Monthly(request.Year, request.Month, wageRegion);
                if (basicFull <= 0)
                {
                    item.Warnings.Add("Chưa có lương cơ bản, chỉ tính lương sản phẩm và hoa hồng");
                }
                else if (basicFull < minimumWage)
                {
                    item.Warnings.Add(wageRegion.HasValue
                        ? $"Lương cơ bản thấp hơn lương tối thiểu vùng {wageRegion} ({FormatVnd(minimumWage)})"
                        : $"Lương cơ bản thấp hơn lương tối thiểu vùng I ({FormatVnd(minimumWage)}); chi nhánh chưa khai vùng lương");
                }

                decimal standardDays = config?.StandardWorkingDays > 0 ? config.StandardWorkingDays : 26;
                item.StandardWorkingDays = standardDays;
                item.SalaryConfigId = config?.Id;
                decimal actualDays = Math.Min(summary.PaidDays, standardDays);
                if (actualDays < 0)
                {
                    actualDays = 0;
                }

                item.ActualWorkingDays = actualDays;

                decimal basicPaid = Math.Round(basicFull * actualDays / standardDays, 0, MidpointRounding.AwayFromZero);
                item.BasicSalaryPaid = basicPaid;

                List<SalaryLineItemEntity> lines =
                [
                    PayrollLineFactory.Income(SalaryItemCode.Basic, "Lương cơ bản (theo công)", basicPaid, 1,
                        WorkingDaysNote(summary, actualDays, standardDays)),
                ];

                int order = 10;
                decimal insurable = basicFull;
                foreach (AllowanceEntity? alw in allowances.Where(a => a.CompanyId == null || a.CompanyId == emp.CompanyId))
                {
                    SalaryLineItemEntity line = PayrollLineFactory.Income(
                        alw.Code.ToUpperInvariant(),
                        alw.Name,
                        alw.DefaultAmount ?? 0,
                        order++,
                        "Phụ cấp mặc định");
                    line.IsTaxable = alw.IsTaxable;
                    lines.Add(line);
                    insurable += alw.IsInsurable ? line.Amount : 0;
                }

                if (historyMap.TryGetValue(emp.Id, out EmployeeSalaryHistoryEntity? h2) && h2.Allowance is > 0)
                {
                    lines.Add(PayrollLineFactory.Income("ALLOWANCE", "Phụ cấp (lịch sử lương)", h2.Allowance.Value, order++));
                }

                foreach (CashAdditionSlipEntity? add in additions.Where(x => x.EmployeeId == emp.Id))
                {
                    lines.Add(PayrollLineFactory.Income(
                        SalaryItemCode.Bonus,
                        add.AdditionType ?? "Thưởng/thu nhập thêm",
                        add.Amount,
                        order++,
                        add.Reason));
                }

                AddOvertimeLines(lines, summary, basicFull / (standardDays * 8m), request);

                if (VietnamPitCalculator.IsOvertimeExempt(request.Year))
                {
                    lines.Where(x => x.ItemCode is SalaryItemCode.Overtime or SalaryItemCode.Night).ToList().ForEach(x => x.IsTaxable = false);
                }

                int deps = dependentCounts.GetValueOrDefault(emp.Id);
                variablePay.AddPieceWorkAndCommission(emp.Id, lines);
                item.Variables = variablePay.Variables(emp.Id, summary, basicFull, basicPaid, standardDays, actualDays, emp.JoinDate, deps);
                variablePay.ApplyFormulas(emp.CompanyId, config?.Id, lines, item.Variables, item.Warnings);

                // Tiền công ty hoàn lại khoản đã chi, không phải thu nhập chịu thuế
                foreach (ExpenseClaimEntity claim in expenses.Where(x => x.EmployeeId == emp.Id).OrderBy(x => x.Code))
                {
                    SalaryLineItemEntity line = PayrollLineFactory.Income(
                        SalaryItemCode.Expense, SalaryApproval.ExpenseLineName(claim), claim.ApprovedAmount ?? claim.TotalAmount, 95, claim.Title);
                    line.IsTaxable = false;
                    lines.Add(line);
                }

                item.InsuranceBase = insurable;
                decimal insuranceBase = Math.Min(insurable, VietnamInsuranceCap.SocialAndHealth(request.Year, request.Month));
                decimal unemploymentBase = Math.Min(insurable, VietnamInsuranceCap.Unemployment(request.Year, request.Month, wageRegion));
                decimal bhTotal = 0;
                if (config != null && insuranceBase > 0)
                {
                    void AddBh(string code, string name, decimal salaryBase, decimal rate, int ord)
                    {
                        decimal amt = Math.Round(salaryBase * rate / 100m, 0, MidpointRounding.AwayFromZero);
                        if (amt <= 0)
                        {
                            return;
                        }

                        lines.Add(PayrollLineFactory.Deduction(code, name, amt, ord));
                        bhTotal += amt;
                    }
                    AddBh(SalaryItemCode.Bhxh, "BHXH", insuranceBase, config.BhxhEmployeeRate, 100);
                    AddBh(SalaryItemCode.Bhyt, "BHYT", insuranceBase, config.BhytEmployeeRate, 101);
                    AddBh(SalaryItemCode.Bhtn, "BHTN", unemploymentBase, config.BhtnEmployeeRate, 102);
                }

                foreach (AdvanceEntity? adv in advances.Where(x => x.EmployeeId == emp.Id))
                {
                    lines.Add(PayrollLineFactory.Deduction(SalaryItemCode.Advance, "Tạm ứng", adv.Amount, 110, adv.Reason));
                }

                foreach (DeductionSlipEntity? ded in deductions.Where(x => x.EmployeeId == emp.Id))
                {
                    lines.Add(PayrollLineFactory.Deduction(
                        SalaryItemCode.OtherDeduction,
                        ded.DeductionType ?? "Khấu trừ",
                        ded.Amount,
                        120,
                        ded.Reason));
                }

                decimal gross = lines.Where(x => x.ItemType == SalaryItemType.Income).Sum(x => x.Amount);
                decimal pit = 0;
                if (request.ComputePit)
                {
                    decimal exempt = lines.Where(x => x.ItemType == SalaryItemType.Income && !x.IsTaxable).Sum(x => x.Amount);
                    decimal taxable = VietnamPitCalculator.ComputeTaxableIncome(
                        gross - exempt, bhTotal, deps, personalDeduction, dependentDeduction);
                    pit = VietnamPitCalculator.ComputeMonthlyTax(taxable, request.Year);
                    if (pit > 0)
                    {
                        lines.Add(PayrollLineFactory.Deduction(SalaryItemCode.Pit, "Thuế TNCN", pit, 130,
                            $"Phụ thuộc: {deps}"));
                    }
                }

                decimal deduction = lines.Where(x => x.ItemType == SalaryItemType.Deduction).Sum(x => x.Amount);
                item.GrossSalary = gross;
                item.TotalDeduction = deduction;
                item.NetSalary = gross - deduction;
                item.PitAmount = pit;
                item.LineItems = lines.OrderBy(x => x.DisplayOrder).Select(SalaryMapper.ToLineDto).ToList();
                item.CanCreate = true;
                result.Items.Add(item);
                result.ReadyCount++;
                result.TotalGross += gross;
                result.TotalNet += item.NetSalary;
            }

            result.TotalEmployees = result.Items.Count;
            return result;
        }

        private static string WorkingDaysNote(TimekeepingSummaryEntity summary, decimal actualDays, decimal standardDays)
        {
            string note = $"{actualDays:0.##}/{standardDays:0.##} ngày";
            if (summary.PaidLeaveDays > 0)
            {
                note += $", gồm {summary.PaidLeaveDays:0.##} ngày phép có lương";
            }

            return summary.HolidayDays > 0 ? $"{note}, {summary.HolidayDays:0.##} ngày lễ" : note;
        }

        /// <summary>Tăng ca theo loại ngày, làm đêm và tăng ca ban đêm (Điều 98 Bộ luật Lao động 2019).</summary>
        private static void AddOvertimeLines(
            List<SalaryLineItemEntity> lines, TimekeepingSummaryEntity summary, decimal hourly, PayrollRunRequest request)
        {
            void Add(string code, string name, decimal minutes, decimal rate, int order)
            {
                decimal amount = Math.Round(minutes / 60m * hourly * rate, 0, MidpointRounding.AwayFromZero);
                if (amount > 0)
                {
                    lines.Add(PayrollLineFactory.Income(code, name, amount, order, $"{minutes:0.##} phút × {rate:0.##}"));
                }
            }

            int normal = summary.TotalOtMinutes - summary.OtDayOffMinutes - summary.OtHolidayMinutes;
            Add(SalaryItemCode.Overtime, "Làm thêm ngày thường", normal, request.OvertimeRateMultiplier, 50);
            Add(SalaryItemCode.Overtime, "Làm thêm ngày nghỉ hằng tuần", summary.OtDayOffMinutes, request.DayOffOvertimeRate, 51);
            Add(SalaryItemCode.Overtime, "Làm thêm ngày lễ", summary.OtHolidayMinutes, request.HolidayOvertimeRate, 52);
            Add(SalaryItemCode.Night, "Làm việc ban đêm", summary.TotalNightMinutes, request.NightRate, 53);
            Add(SalaryItemCode.Night, "Làm thêm giờ ban đêm", summary.OtNightWeightedMinutes, request.NightOvertimeRate, 54);
        }

        private static string FormatVnd(decimal amount)
        {
            return amount.ToString("#,0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + " đ";
        }
    }
}
