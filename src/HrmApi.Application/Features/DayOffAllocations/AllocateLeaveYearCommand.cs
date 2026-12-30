using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.DayOffAllocations
{
    /// <summary>
    /// Cấp quỹ phép năm theo quy tắc khai ở loại nghỉ: số ngày mỗi năm, thâm niên, năm đầu theo tỷ lệ, chuyển phép dư.
    /// Quỹ đã cấp hoặc nhân sự đã nhập tay thì giữ nguyên, nên chạy lại nhiều lần không bị cộng dồn.
    /// </summary>
    public class AllocateLeaveYearCommand : IRequest<AllocateLeaveYearResultDto>
    {
        public int Year { get; set; }
        public Guid? CompanyId { get; set; }

        /// <summary>Để trống là mọi loại nghỉ bật tự cấp.</summary>
        public Guid? DayOffConfigId { get; set; }

        /// <summary>Chỉ tính để xem trước, không lưu.</summary>
        public bool DryRun { get; set; }
    }

    public class AllocateLeaveYearResultDto
    {
        public int Year { get; set; }
        public int CreatedCount { get; set; }
        public int KeptCount { get; set; }
        public List<AllocateLeaveYearItemDto> Items { get; set; } = [];
    }

    public class AllocateLeaveYearItemDto
    {
        public Guid EmployeeId { get; set; }
        public string? EmployeeCode { get; set; }
        public string? EmployeeName { get; set; }
        public string? DayOffConfigName { get; set; }
        public decimal BaseDays { get; set; }
        public decimal SeniorityDays { get; set; }
        public decimal CarriedDays { get; set; }
        public DateOnly? CarryExpiresOn { get; set; }
        public decimal TotalDays { get; set; }

        /// <summary>Đã có quỹ từ trước nên giữ nguyên.</summary>
        public bool Kept { get; set; }
    }

    public class AllocateLeaveYearCommandHandler : IRequestHandler<AllocateLeaveYearCommand, AllocateLeaveYearResultDto>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;

        public AllocateLeaveYearCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }

        public async Task<AllocateLeaveYearResultDto> Handle(AllocateLeaveYearCommand request, CancellationToken cancellationToken)
        {
            if (request.Year is < 2000 or > 2100)
            {
                throw new BusinessException("Năm không hợp lệ.");
            }

            AllocateLeaveYearResultDto result = new() { Year = request.Year };
            List<DayOffConfigEntity> configs = await _context.DayOffConfigEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.IsActive && x.DeductBalance
                    && (request.DayOffConfigId.HasValue ? x.Id == request.DayOffConfigId : x.AutoAllocate)
                    && (request.CompanyId == null || x.CompanyId == null || x.CompanyId == request.CompanyId))
                .ToListAsync(cancellationToken);
            if (configs.Count == 0)
            {
                return request.DayOffConfigId.HasValue
                    ? throw new BusinessException("Loại nghỉ không tồn tại hoặc không trừ quỹ phép.")
                    : result;
            }

            DateTime yearStart = new(request.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            DateTime nextYear = yearStart.AddYears(1);
            List<EmployeeEntity> employees = await _context.EmployeeEntities.AsNoTracking()
                .Where(x => !x.IsDeleted
                    && x.JoinDate < nextYear
                    && (x.ResignationDate == null || x.ResignationDate >= yearStart)
                    && (request.CompanyId == null || x.CompanyId == request.CompanyId))
                .OrderBy(x => x.Code)
                .ToListAsync(cancellationToken);
            List<Guid> configIds = configs.Select(x => x.Id).ToList();
            List<Guid> employeeIds = employees.Select(x => x.Id).ToList();
            List<DayOffConfigEmployeeEntity> rows = await _context.DayOffConfigEmployeeEntities
                .Where(x => !x.IsDeleted
                    && configIds.Contains(x.DayOffConfigId)
                    && (x.Year == request.Year || x.Year == request.Year - 1)
                    && (request.CompanyId == null || employeeIds.Contains(x.EmployeeId)))
                .ToListAsync(cancellationToken);
            Dictionary<(Guid, Guid, int), DayOffConfigEmployeeEntity> byKey = rows
                .GroupBy(x => (x.EmployeeId, x.DayOffConfigId, x.Year))
                .ToDictionary(g => g.Key, g => g.First());
            Dictionary<(Guid EmployeeId, Guid ConfigId), List<(DateOnly Date, decimal Days)>> lastYearLeaves =
                configs.Any(x => x.CarryOverMaxDays > 0)
                    ? await LeaveBalanceHelper.LoadLeavesAsync(_context, employeeIds, request.Year - 1, null, cancellationToken)
                    : [];

            foreach (DayOffConfigEntity config in configs)
            {
                foreach (EmployeeEntity employee in employees.Where(x => config.CompanyId == null || x.CompanyId == config.CompanyId))
                {
                    AllocateLeaveYearItemDto item = new()
                    {
                        EmployeeId = employee.Id,
                        EmployeeCode = employee.Code,
                        EmployeeName = employee.FullName ?? $"{employee.LastName} {employee.FirstName}".Trim(),
                        DayOffConfigName = config.Name,
                    };
                    result.Items.Add(item);

                    DayOffConfigEmployeeEntity? current = byKey.GetValueOrDefault((employee.Id, config.Id, request.Year));
                    if (current?.AllocatedAt != null)
                    {
                        item.Kept = true;
                        item.SeniorityDays = current.SeniorityDays;
                        item.BaseDays = current.AllocatedDays - current.SeniorityDays;
                        item.CarriedDays = current.CarriedDays;
                        item.CarryExpiresOn = current.CarryExpiresOn;
                        item.TotalDays = current.AllocatedDays + current.CarriedDays;
                        result.KeptCount++;
                        continue;
                    }

                    (item.BaseDays, item.SeniorityDays) = Entitlement(config, DateOnly.FromDateTime(employee.JoinDate), request.Year);
                    if (config.CarryOverMaxDays > 0
                        && byKey.TryGetValue((employee.Id, config.Id, request.Year - 1), out DayOffConfigEmployeeEntity? last))
                    {
                        decimal left = LeaveBalanceHelper.Create(last, config, lastYearLeaves.GetValueOrDefault((employee.Id, config.Id)))
                            .RemainingOn(new DateOnly(request.Year - 1, 12, 31));
                        item.CarriedDays = Math.Min(left, config.CarryOverMaxDays);
                        item.CarryExpiresOn = item.CarriedDays > 0 && config.CarryOverExpiryMonth is >= 1 and <= 12
                            ? new DateOnly(request.Year, config.CarryOverExpiryMonth.Value,
                                DateTime.DaysInMonth(request.Year, config.CarryOverExpiryMonth.Value))
                            : null;
                    }

                    item.TotalDays = item.BaseDays + item.SeniorityDays + item.CarriedDays;
                    result.CreatedCount++;
                    if (request.DryRun)
                    {
                        continue;
                    }

                    DateTime now = DateTime.UtcNow;
                    if (current == null)
                    {
                        current = new DayOffConfigEmployeeEntity
                        {
                            EmployeeId = employee.Id,
                            DayOffConfigId = config.Id,
                            Year = request.Year,
                            CreatedAt = now,
                            CreatedBy = _currentUser.UserId ?? Guid.Empty,
                        };
                        _ = _context.DayOffConfigEmployeeEntities.Add(current);
                    }

                    current.AllocatedDays = item.BaseDays + item.SeniorityDays;
                    current.SeniorityDays = item.SeniorityDays;
                    current.CarriedDays = item.CarriedDays;
                    current.CarryExpiresOn = item.CarryExpiresOn;
                    current.AllocatedAt = now;
                    current.UpdatedBy = _currentUser.UserId;
                    LeaveBalanceHelper.SetUsed(current, current.UsedDays);
                }
            }

            if (!request.DryRun)
            {
                _ = await _context.SaveChangesAsync(cancellationToken);
            }

            return result;
        }

        /// <summary>
        /// Thâm niên tính tới 31/12 của năm cấp. Năm đầu làm chưa đủ 12 tháng thì nhân theo số tháng, vào làm sau ngày 15 không tính tháng đó,
        /// kết quả làm tròn tới nửa ngày.
        /// </summary>
        internal static (decimal BaseDays, decimal SeniorityDays) Entitlement(DayOffConfigEntity config, DateOnly joined, int year)
        {
            if (joined.Year == year && config.ProrateFirstYear)
            {
                int months = 12 - joined.Month + (joined.Day <= 15 ? 1 : 0);
                decimal days = config.DefaultDaysPerYear * months / 12m;
                return (Math.Round(days * 2, 0, MidpointRounding.AwayFromZero) / 2, 0);
            }

            // Từ ngày vào làm tới hết 31/12, đủ ngày kỷ niệm nào thì tính năm đó
            int worked = Math.Max(0, year - joined.Year - (joined is { Month: 1, Day: 1 } ? -1 : 0));
            decimal seniority = config.SeniorityStepYears > 0 ? worked / config.SeniorityStepYears : 0;
            return (config.DefaultDaysPerYear, seniority);
        }
    }
}
