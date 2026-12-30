using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Mappings;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Timekeepings.Commands
{
    public class ManualAdjustTimekeepingCommand : ManualAdjustTimekeepingFields, IRequest<bool> { }

    public class ManualAdjustTimekeepingCommandHandler : IRequestHandler<ManualAdjustTimekeepingCommand, bool>
    {
        private readonly IApplicationDbContext _context;
        private readonly IActionLogService _actionLog;
        private readonly IAttendanceRuleService _rules;

        public ManualAdjustTimekeepingCommandHandler(
            IApplicationDbContext context,
            IActionLogService actionLog,
            IAttendanceRuleService rules)
        {
            _context = context;
            _actionLog = actionLog;
            _rules = rules;
        }

        public async Task<bool> Handle(ManualAdjustTimekeepingCommand request, CancellationToken cancellationToken)
        {
            TimekeepingEntity? entity = await _context.TimekeepingEntities
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            if (entity == null)
            {
                return false;
            }

            object oldValue = TimekeepingMapper.ToLogObject(entity);

            if (request.CheckInAt.HasValue)
            {
                entity.CheckInAt = request.CheckInAt;
            }

            if (request.CheckOutAt.HasValue)
            {
                entity.CheckOutAt = request.CheckOutAt;
            }

            if (request.Note != null)
            {
                entity.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
            }

            if (request.Status.HasValue)
            {
                entity.Status = request.Status.Value;
            }
            else
            {
                EmployeeEntity employee = await _rules.ResolveEmployeeAsync(entity.EmployeeId, cancellationToken);
                WorkWindowResult window = await _rules.ResolveWorkWindowAsync(employee, entity.WorkDate, cancellationToken);
                AttendanceStandardResult standard = await _rules.ResolveStandardAsync(entity.BranchId ?? employee.BranchId, employee.CompanyId, cancellationToken);
                _rules.ComputeStatus(entity, window, standard);
                await _rules.FinalizeOtAndNightAsync(entity, window, standard, cancellationToken);
            }

            entity.IsManualAdjusted = true;
            entity.UpdatedAt = DateTime.UtcNow;
            _ = await _context.SaveChangesAsync(cancellationToken);

            await _actionLog.LogActionAsync(
                ActionType.UPDATE,
                "TimekeepingEntity",
                entity.Id,
                oldValue,
                TimekeepingMapper.ToLogObject(entity),
                "Admin điều chỉnh chấm công");

            return true;
        }
    }

    public class SummarizeMonthTimekeepingCommand : IRequest<int>
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public Guid? CompanyId { get; set; }
        public Guid? BranchId { get; set; }
    }

    public class SummarizeMonthTimekeepingCommandHandler : IRequestHandler<SummarizeMonthTimekeepingCommand, int>
    {
        private readonly IApplicationDbContext _context;
        private readonly IActionLogService _actionLog;
        private readonly IAttendanceRuleService _rules;

        public SummarizeMonthTimekeepingCommandHandler(
            IApplicationDbContext context,
            IActionLogService actionLog,
            IAttendanceRuleService rules)
        {
            _context = context;
            _actionLog = actionLog;
            _rules = rules;
        }

        public async Task<int> Handle(SummarizeMonthTimekeepingCommand request, CancellationToken cancellationToken)
        {
            if (request.Year < 2000 || request.Month < 1 || request.Month > 12)
            {
                throw new BusinessException("Năm/tháng không hợp lệ.");
            }

            var from = new DateOnly(request.Year, request.Month, 1);
            DateOnly to = from.AddMonths(1).AddDays(-1);

            // Cả nhân viên chỉ có ca mặc định mà chưa chấm lần nào, nếu không họ biến mất khỏi bảng công và bảng lương
            IQueryable<EmployeeEntity> query = _context.EmployeeEntities.AsNoTracking()
                .Where(e => !e.IsDeleted
                    && (_context.WorkScheduledEmployeeEntities.Any(x => x.EmployeeId == e.Id && !x.IsDeleted && x.WorkDate >= from && x.WorkDate <= to)
                        || _context.TimekeepingEntities.Any(x => x.EmployeeId == e.Id && !x.IsDeleted && x.WorkDate >= from && x.WorkDate <= to)
                        || _context.EmployeeWorkPatternEntities.Any(x => x.EmployeeId == e.Id && !x.IsDeleted && x.IsActive
                            && x.EffectiveFrom <= to && (x.EffectiveTo == null || x.EffectiveTo >= from))));
            if (request.CompanyId.HasValue && request.CompanyId != Guid.Empty)
            {
                query = query.Where(e => e.CompanyId == request.CompanyId);
            }

            if (request.BranchId.HasValue && request.BranchId != Guid.Empty)
            {
                query = query.Where(e => e.BranchId == request.BranchId);
            }

            List<EmployeeEntity> employees = await query.ToListAsync(cancellationToken);
            Dictionary<Guid, HashSet<DateOnly>> holidaysByCompany = [];
            foreach (Guid companyId in employees.Select(x => x.CompanyId ?? Guid.Empty).Distinct())
            {
                holidaysByCompany[companyId] = await LeaveDayCalculator.LoadHolidayDatesAsync(
                    _context, from, to, companyId == Guid.Empty ? null : companyId, cancellationToken);
            }

            int summarized = 0;
            foreach (EmployeeEntity employee in employees)
            {
                await SummarizeEmployeeAsync(employee, from, to, holidaysByCompany[employee.CompanyId ?? Guid.Empty], cancellationToken);
                summarized++;
            }

            await _actionLog.LogActionAsync(
                ActionType.UPDATE,
                "TimekeepingSummaryEntity",
                null,
                null,
                new { request.Year, request.Month, request.CompanyId, request.BranchId, Count = summarized },
                $"Tổng hợp công tháng {request.Month}/{request.Year}");

            return summarized;
        }

        private async Task SummarizeEmployeeAsync(
            EmployeeEntity employee, DateOnly from, DateOnly to, HashSet<DateOnly> holidays, CancellationToken cancellationToken)
        {
            // Ngày chưa tới thì chưa tính vắng, cũng chưa trả lương
            DateOnly today = BusinessDateHelper.Today();
            HashSet<DateOnly> workDates = await _rules.GetWorkDatesAsync(employee, from, to, cancellationToken);
            _ = workDates.RemoveWhere(x => x > today);

            List<TimekeepingEntity> records = await _context.TimekeepingEntities
                .Where(x => x.EmployeeId == employee.Id && !x.IsDeleted && x.WorkDate >= from && x.WorkDate <= to)
                .ToListAsync(cancellationToken);
            var leaves = await (
                from l in _context.RegisterDayOffEntities.AsNoTracking()
                join c in _context.DayOffConfigEntities.AsNoTracking() on l.DayOffConfigId equals (Guid?)c.Id into configs
                from c in configs.DefaultIfEmpty()
                where l.EmployeeId == employee.Id && !l.IsDeleted && l.Status == DayOffStatus.APPROVED && l.FromDate <= to && l.ToDate >= @from
                select new { l.FromDate, l.ToDate, l.Session, l.TotalDays, IsPaid = c == null || c.IsPaid })
                .ToListAsync(cancellationToken);
            HashSet<DateOnly> restDayOvertime = (await _context.OvertimeRequestEntities.AsNoTracking()
                .Where(x => x.EmployeeId == employee.Id && !x.IsDeleted && x.Status == OvertimeRequestStatus.Approved
                    && x.WorkDate >= from && x.WorkDate <= to
                    && (x.OtType == OvertimeType.DayOff || x.OtType == OvertimeType.Holiday))
                .Select(x => x.WorkDate)
                .ToListAsync(cancellationToken)).ToHashSet();

            decimal workDays = 0, paidLeave = 0, unpaidLeave = 0, holidayDays = 0;
            foreach (DateOnly date in workDates.Union(records.Select(x => x.WorkDate)).Order())
            {
                TimekeepingEntity? record = records.FirstOrDefault(x => x.WorkDate == date);
                bool isWorkDate = workDates.Contains(date);
                if (holidays.Contains(date) && isWorkDate)
                {
                    // Lễ được hưởng nguyên lương; có đi làm thì phần làm trả theo đơn tăng ca ngày lễ
                    holidayDays++;
                    continue;
                }

                decimal paid = 0, unpaid = 0;
                foreach (var leave in leaves.Where(x => x.FromDate <= date && x.ToDate >= date))
                {
                    decimal part = leave.Session == LeaveSession.FULL ? 1 : leave.TotalDays;
                    paid += leave.IsPaid ? part : 0;
                    unpaid += leave.IsPaid ? 0 : part;
                }

                paid = Math.Min(1, paid);
                unpaid = Math.Min(1 - paid, unpaid);
                bool wholeLeave = paid + unpaid >= LeaveWindowHelper.WholeDay;

                if (isWorkDate && date < today)
                {
                    record = MarkMissing(record, employee, date, wholeLeave, records);
                }

                if (isWorkDate)
                {
                    paidLeave += paid;
                    unpaidLeave += unpaid;
                }
                else if (restDayOvertime.Contains(date))
                {
                    continue;
                }

                // Quên chấm ra thì chưa đủ một công, dù trạng thái đang là đi muộn
                if (record?.Status is AttendanceStatus.ON_TIME or AttendanceStatus.LATE or AttendanceStatus.EARLY
                    && (record.CheckOutAt.HasValue || record.IsManualAdjusted))
                {
                    workDays += 1 - paid - unpaid;
                }
            }

            TimekeepingSummaryEntity? summary = await _context.TimekeepingSummaryEntities
                .FirstOrDefaultAsync(x => x.EmployeeId == employee.Id && x.Year == from.Year && x.Month == from.Month && !x.IsDeleted, cancellationToken);
            if (summary == null)
            {
                summary = new TimekeepingSummaryEntity { EmployeeId = employee.Id, Year = from.Year, Month = from.Month, CreatedAt = DateTime.UtcNow };
                _ = _context.TimekeepingSummaryEntities.Add(summary);
            }

            summary.CompanyId = employee.CompanyId;
            summary.BranchId = employee.BranchId;
            summary.OnTimeDays = records.Count(r => r.Status == AttendanceStatus.ON_TIME);
            summary.LateDays = records.Count(r => r.Status == AttendanceStatus.LATE);
            summary.EarlyDays = records.Count(r => r.Status == AttendanceStatus.EARLY);
            summary.LeaveDays = records.Count(r => r.Status == AttendanceStatus.LEAVE);
            summary.AbsentDays = records.Count(r => r.Status == AttendanceStatus.ABSENT);
            summary.IncompleteDays = records.Count(r => r.Status == AttendanceStatus.INCOMPLETE);
            summary.WorkingDays = summary.OnTimeDays + summary.LateDays + summary.EarlyDays;
            summary.PaidLeaveDays = Math.Round(paidLeave, 2);
            summary.UnpaidLeaveDays = Math.Round(unpaidLeave, 2);
            summary.HolidayDays = holidayDays;
            summary.PaidDays = Math.Round(workDays + paidLeave + holidayDays, 2);
            summary.TotalWorkedMinutes = records.Sum(r => r.WorkedMinutes);
            summary.TotalLateMinutes = records.Sum(r => r.LateMinutes);
            summary.TotalEarlyMinutes = records.Sum(r => r.EarlyMinutes);
            summary.TotalOtMinutes = records.Sum(r => r.OtMinutes);
            summary.OtDayOffMinutes = records.Sum(r => r.OtDayOffMinutes);
            summary.OtHolidayMinutes = records.Sum(r => r.OtHolidayMinutes);
            summary.OtNightWeightedMinutes = records.Sum(r => r.OtNightWeightedMinutes);
            summary.TotalNightMinutes = records.Sum(r => r.NightMinutes);
            summary.UpdatedAt = DateTime.UtcNow;
            _ = await _context.SaveChangesAsync(cancellationToken);
        }

        /// <summary>Ngày làm việc đã qua mà không chấm vào thì ghi vắng hoặc nghỉ phép. Dòng nhân sự đã chỉnh tay thì giữ nguyên.</summary>
        private TimekeepingEntity? MarkMissing(
            TimekeepingEntity? record, EmployeeEntity employee, DateOnly date, bool wholeLeave, List<TimekeepingEntity> records)
        {
            AttendanceStatus missing = wholeLeave ? AttendanceStatus.LEAVE : AttendanceStatus.ABSENT;
            if (record == null)
            {
                record = new TimekeepingEntity
                {
                    EmployeeId = employee.Id,
                    CompanyId = employee.CompanyId,
                    BranchId = employee.BranchId,
                    WorkDate = date,
                    Status = missing,
                    CreatedAt = DateTime.UtcNow,
                };
                _ = _context.TimekeepingEntities.Add(record);
                records.Add(record);
            }
            else if (!record.CheckInAt.HasValue && !record.CheckOutAt.HasValue && !record.IsManualAdjusted && record.Status != missing)
            {
                record.Status = missing;
                record.UpdatedAt = DateTime.UtcNow;
            }

            return record;
        }
    }
}
