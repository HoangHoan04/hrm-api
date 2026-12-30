using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Common.Helpers
{
    /// <summary>
    /// Quỹ phép của một nhân viên trong năm. Phép chuyển từ năm trước được trừ trước và chỉ dùng cho đơn nghỉ tới ngày hết hạn.
    /// </summary>
    /// <param name="Allocated">Số ngày cấp cho năm này.</param>
    /// <param name="Carried">Số ngày chuyển từ năm trước.</param>
    /// <param name="CarryExpiresOn">Ngày cuối dùng được phép chuyển. Null là cả năm.</param>
    /// <param name="Leaves">Ngày bắt đầu và số ngày của các đơn đang chờ hoặc đã duyệt.</param>
    public sealed record LeaveBalance(
        decimal Allocated, decimal Carried, DateOnly? CarryExpiresOn, IReadOnlyCollection<(DateOnly Date, decimal Days)> Leaves)
    {
        /// <summary>Tổng số ngày dùng được cho đơn nghỉ vào ngày này, gồm cả phần đã dùng.</summary>
        public decimal TotalOn(DateOnly date)
        {
            if (!CarryExpiresOn.HasValue || date <= CarryExpiresOn.Value)
            {
                return Allocated + Carried;
            }

            decimal usedInTime = Leaves.Where(x => x.Date <= CarryExpiresOn.Value).Sum(x => x.Days);
            return Allocated + Math.Min(Carried, usedInTime);
        }

        public decimal RemainingOn(DateOnly date)
        {
            return Math.Max(0, TotalOn(date) - Leaves.Sum(x => x.Days));
        }
    }

    public static class LeaveBalanceHelper
    {
        public static async Task EnsureBalanceAsync(
            IApplicationDbContext context,
            Guid employeeId,
            DayOffConfigEntity config,
            decimal requestDays,
            DateOnly leaveDate,
            CancellationToken cancellationToken)
        {
            if (!config.DeductBalance)
            {
                return;
            }

            bool hasAllocation = await context.DayOffConfigEmployeeEntities.AsNoTracking()
                .AnyAsync(x =>
                    x.EmployeeId == employeeId
                    && x.DayOffConfigId == config.Id
                    && x.Year == leaveDate.Year
                    && !x.IsDeleted, cancellationToken);

            if (!hasAllocation && config.DefaultDaysPerYear <= 0)
            {
                throw new BusinessException(
                    "Nhân viên chưa được cấp quỹ phép năm. Vui lòng liên hệ HR cấp phát trước khi đăng ký.");
            }

            decimal remaining = await GetRemainingAsync(context, employeeId, config, leaveDate, null, cancellationToken);
            if (requestDays > remaining)
            {
                throw new BusinessException(
                    $"Số ngày phép còn lại không đủ (còn {remaining:0.##} ngày, yêu cầu {requestDays:0.##} ngày).");
            }
        }

        /// <param name="context">CSDL.</param>
        /// <param name="employeeId">Nhân viên.</param>
        /// <param name="config">Loại nghỉ.</param>
        /// <param name="leaveDate">Ngày nghỉ, quyết định năm và phép chuyển còn hạn hay không.</param>
        /// <param name="exceptLeaveId">Đơn đang xét duyệt, không tính vào phần đã dùng.</param>
        /// <param name="cancellationToken">Hủy.</param>
        public static async Task<decimal> GetRemainingAsync(
            IApplicationDbContext context,
            Guid employeeId,
            DayOffConfigEntity config,
            DateOnly leaveDate,
            Guid? exceptLeaveId,
            CancellationToken cancellationToken)
        {
            DayOffConfigEmployeeEntity? allocation = await context.DayOffConfigEmployeeEntities.AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.EmployeeId == employeeId
                    && x.DayOffConfigId == config.Id
                    && x.Year == leaveDate.Year
                    && !x.IsDeleted, cancellationToken);
            Dictionary<(Guid, Guid), List<(DateOnly, decimal)>> leaves =
                await LoadLeavesAsync(context, [employeeId], leaveDate.Year, exceptLeaveId, cancellationToken);
            return Create(allocation, config, leaves.GetValueOrDefault((employeeId, config.Id))).RemainingOn(leaveDate);
        }

        /// <summary>Ngày dùng để hiện số dư của một năm: hôm nay, hoặc đầu năm nếu là năm sau, cuối năm nếu đã qua.</summary>
        public static DateOnly AsOf(int year)
        {
            DateOnly today = BusinessDateHelper.Today();
            return today.Year == year ? today : today.Year < year ? new DateOnly(year, 1, 1) : new DateOnly(year, 12, 31);
        }

        public static LeaveBalance Create(
            DayOffConfigEmployeeEntity? allocation, DayOffConfigEntity? config, List<(DateOnly, decimal)>? leaves)
        {
            return allocation == null
                ? new LeaveBalance(config?.DefaultDaysPerYear ?? 0, 0, null, leaves ?? [])
                : new LeaveBalance(allocation.AllocatedDays, allocation.CarriedDays, allocation.CarryExpiresOn, leaves ?? []);
        }

        /// <summary>Đơn đang chờ và đã duyệt trong năm, gom theo nhân viên và loại nghỉ. Đơn tính vào năm của ngày bắt đầu.</summary>
        public static async Task<Dictionary<(Guid EmployeeId, Guid ConfigId), List<(DateOnly Date, decimal Days)>>> LoadLeavesAsync(
            IApplicationDbContext context,
            IReadOnlyCollection<Guid> employeeIds,
            int year,
            Guid? exceptLeaveId,
            CancellationToken cancellationToken)
        {
            DateOnly yearStart = new(year, 1, 1);
            DateOnly yearEnd = new(year, 12, 31);
            var rows = await context.RegisterDayOffEntities.AsNoTracking()
                .Where(x => employeeIds.Contains(x.EmployeeId)
                    && !x.IsDeleted
                    && x.DayOffConfigId != null
                    && x.Id != exceptLeaveId
                    && (x.Status == DayOffStatus.PENDING || x.Status == DayOffStatus.APPROVED)
                    && x.FromDate >= yearStart
                    && x.FromDate <= yearEnd)
                .Select(x => new { x.EmployeeId, ConfigId = x.DayOffConfigId!.Value, x.FromDate, x.TotalDays })
                .ToListAsync(cancellationToken);
            return rows.GroupBy(x => (x.EmployeeId, x.ConfigId))
                .ToDictionary(g => g.Key, g => g.Select(x => (x.FromDate, x.TotalDays)).ToList());
        }

        public static async Task ApplyApprovedUsageAsync(
            IApplicationDbContext context,
            RegisterDayOffEntity leave,
            CancellationToken cancellationToken)
        {
            DayOffConfigEntity? config = await FindDeductibleConfigAsync(context, leave, cancellationToken);
            if (config == null)
            {
                return;
            }

            DayOffConfigEmployeeEntity? allocation = await FindAllocationAsync(context, leave, config.Id, cancellationToken);
            if (allocation == null)
            {
                allocation = new DayOffConfigEmployeeEntity
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = leave.EmployeeId,
                    DayOffConfigId = config.Id,
                    Year = leave.FromDate.Year,
                    AllocatedDays = config.DefaultDaysPerYear,
                    CreatedBy = leave.UpdatedBy ?? Guid.Empty,
                    CreatedAt = DateTime.UtcNow,
                };
                _ = context.DayOffConfigEmployeeEntities.Add(allocation);
            }

            SetUsed(allocation, allocation.UsedDays + leave.TotalDays);
        }

        public static async Task RevertApprovedUsageAsync(
            IApplicationDbContext context,
            RegisterDayOffEntity leave,
            CancellationToken cancellationToken)
        {
            DayOffConfigEntity? config = await FindDeductibleConfigAsync(context, leave, cancellationToken);
            DayOffConfigEmployeeEntity? allocation = config == null
                ? null
                : await FindAllocationAsync(context, leave, config.Id, cancellationToken);
            if (allocation != null)
            {
                SetUsed(allocation, Math.Max(0, allocation.UsedDays - leave.TotalDays));
            }
        }

        public static void SetUsed(DayOffConfigEmployeeEntity allocation, decimal usedDays)
        {
            allocation.UsedDays = usedDays;
            allocation.RemainingDays = Math.Max(0, allocation.AllocatedDays + allocation.CarriedDays - usedDays);
            allocation.UpdatedAt = DateTime.UtcNow;
        }

        private static Task<DayOffConfigEntity?> FindDeductibleConfigAsync(
            IApplicationDbContext context, RegisterDayOffEntity leave, CancellationToken cancellationToken)
        {
            return context.DayOffConfigEntities.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == leave.DayOffConfigId && !x.IsDeleted && x.DeductBalance, cancellationToken);
        }

        private static Task<DayOffConfigEmployeeEntity?> FindAllocationAsync(
            IApplicationDbContext context, RegisterDayOffEntity leave, Guid configId, CancellationToken cancellationToken)
        {
            return context.DayOffConfigEmployeeEntities
                .FirstOrDefaultAsync(x =>
                    x.EmployeeId == leave.EmployeeId
                    && x.DayOffConfigId == configId
                    && x.Year == leave.FromDate.Year
                    && !x.IsDeleted, cancellationToken);
        }
    }
}
