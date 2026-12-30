using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Entities.Organization;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Common.Services
{
    public class AttendanceRuleService : IAttendanceRuleService
    {
        private readonly IApplicationDbContext _context;

        public AttendanceRuleService(IApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<EmployeeEntity> ResolveEmployeeAsync(Guid employeeId, CancellationToken cancellationToken = default)
        {
            EmployeeEntity? employee = await _context.EmployeeEntities
                .FirstOrDefaultAsync(x => x.Id == employeeId && !x.IsDeleted, cancellationToken);
            return employee ?? throw new BusinessException("Không tìm thấy nhân viên.");
        }

        public async Task<WorkWindowResult> ResolveWorkWindowAsync(EmployeeEntity employee, DateOnly workDate, CancellationToken cancellationToken = default)
        {
            WorkWindowResult window = await ResolveShiftAsync(employee, workDate, cancellationToken);
            List<RegisterDayOffEntity> leaves = await _context.RegisterDayOffEntities.AsNoTracking()
                .Where(x => x.EmployeeId == employee.Id
                    && !x.IsDeleted
                    && x.Status == DayOffStatus.APPROVED
                    && x.Session != LeaveSession.FULL
                    && x.FromDate <= workDate
                    && x.ToDate >= workDate)
                .ToListAsync(cancellationToken);
            foreach (RegisterDayOffEntity leave in leaves)
            {
                LeaveWindowHelper.Apply(window, leave);
            }

            return window;
        }

        public async Task<WorkWindowResult> ResolveShiftAsync(EmployeeEntity employee, DateOnly workDate, CancellationToken cancellationToken = default)
        {
            WorkScheduledEmployeeEntity? schedule = await _context.WorkScheduledEmployeeEntities.AsNoTracking()
                .Where(x => x.EmployeeId == employee.Id && x.WorkDate == workDate && !x.IsDeleted)
                .FirstOrDefaultAsync(cancellationToken);

            // Lịch tự tạo từ đơn tăng ca có thể không gắn ca (nhân viên theo giờ của vị trí): dùng giờ mặc định
            bool forced = schedule is { ShiftId: null, ShiftMasterId: null };
            if (schedule != null && !forced)
            {
                WorkWindowResult dayWindow = await ResolveFromDayScheduleAsync(schedule, employee, cancellationToken);
                dayWindow.Source = AttendanceScheduleSource.DayOverride;
                dayWindow.IsScheduledWorkDay = true;
                return dayWindow;
            }

            EmployeeWorkPatternEntity? pattern = await _context.EmployeeWorkPatternEntities.AsNoTracking()
                .Where(x => x.EmployeeId == employee.Id
                    && !x.IsDeleted
                    && x.IsActive
                    && x.PatternType == WorkPatternType.FIXED_WEEKLY
                    && x.EffectiveFrom <= workDate
                    && (x.EffectiveTo == null || x.EffectiveTo >= workDate))
                .OrderByDescending(x => x.EffectiveFrom)
                .FirstOrDefaultAsync(cancellationToken);

            if (pattern != null)
            {
                ShiftMasterEntity master = await _context.ShiftMasterEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == pattern.ShiftMasterId && !x.IsDeleted, cancellationToken)
                    ?? throw new BusinessException(
                        "Ca mặc định đang trỏ tới ShiftMaster không tồn tại. Kiểm tra Admin → Ca mặc định.");

                WorkWindowResult patternWindow = WithBreak(new WorkWindowResult
                {
                    StartTime = master.StartTime,
                    EndTime = master.EndTime,
                    ShiftMasterId = master.Id,
                    BranchId = pattern.BranchId ?? employee.BranchId,
                    IsOvernight = master.IsOvernight || master.EndTime < master.StartTime,
                    Source = AttendanceScheduleSource.WorkPattern,
                    IsScheduledWorkDay = forced || WorkPatternHelper.IsWorkDay(pattern, workDate),
                }, master);

                return patternWindow;
            }

            if (employee.PositionId.HasValue)
            {
                Guid? positionMasterId = await _context.PositionEntities.AsNoTracking()
                    .Where(x => x.Id == employee.PositionId.Value && !x.IsDeleted)
                    .Select(x => x.PositionMasterId)
                    .FirstOrDefaultAsync(cancellationToken);

                if (positionMasterId.HasValue)
                {
                    PositionMasterEntity? pm = await _context.PositionMasterEntities.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Id == positionMasterId.Value && !x.IsDeleted, cancellationToken);
                    if (pm != null && pm.HourWorkingStart.HasValue && pm.HourWorkingEnd.HasValue)
                    {
                        DayOfWeek dow = workDate.DayOfWeek;
                        bool weekday = dow is not DayOfWeek.Saturday and not DayOfWeek.Sunday;
                        return new WorkWindowResult
                        {
                            StartTime = pm.HourWorkingStart.Value,
                            EndTime = pm.HourWorkingEnd.Value,
                            BranchId = employee.BranchId,
                            IsOvernight = pm.HourWorkingEnd.Value < pm.HourWorkingStart.Value,
                            Source = AttendanceScheduleSource.Position,
                            IsScheduledWorkDay = forced || weekday,
                        };
                    }
                }
            }

            throw new BusinessException(
                "Chưa gán ca mặc định (Work Pattern) hoặc lịch ngày cho nhân viên. Admin → Ca/lịch → Ca mặc định.");
        }

        private async Task<WorkWindowResult> ResolveFromDayScheduleAsync(
            WorkScheduledEmployeeEntity schedule,
            EmployeeEntity employee,
            CancellationToken cancellationToken)
        {
            if (schedule.ShiftId.HasValue)
            {
                ShiftEntity? shift = await _context.ShiftEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == schedule.ShiftId.Value && !x.IsDeleted, cancellationToken);
                if (shift != null)
                {
                    ShiftMasterEntity? shiftMaster = await _context.ShiftMasterEntities.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.Id == shift.ShiftMasterId && !x.IsDeleted, cancellationToken);
                    return WithBreak(new WorkWindowResult
                    {
                        StartTime = shift.StartTime,
                        EndTime = shift.EndTime,
                        ShiftId = shift.Id,
                        ShiftMasterId = shift.ShiftMasterId,
                        BranchId = schedule.BranchId ?? shift.BranchId ?? employee.BranchId,
                        IsOvernight = shift.EndTime < shift.StartTime,
                    }, shiftMaster);
                }
            }

            if (schedule.ShiftMasterId.HasValue)
            {
                ShiftMasterEntity? master = await _context.ShiftMasterEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == schedule.ShiftMasterId.Value && !x.IsDeleted, cancellationToken);
                if (master != null)
                {
                    return WithBreak(new WorkWindowResult
                    {
                        StartTime = master.StartTime,
                        EndTime = master.EndTime,
                        ShiftMasterId = master.Id,
                        ShiftId = schedule.ShiftId,
                        BranchId = schedule.BranchId ?? employee.BranchId,
                        IsOvernight = master.IsOvernight || master.EndTime < master.StartTime,
                    }, master);
                }
            }

            throw new BusinessException(
                "Lịch ngày chưa gắn ca (ShiftMaster). Vào Admin → Ca/lịch → Lịch theo ngày.");
        }

        private static WorkWindowResult WithBreak(WorkWindowResult window, ShiftMasterEntity? master)
        {
            if (master == null)
            {
                return window;
            }

            window.BreakStartTime = master.BreakStartTime;
            window.BreakEndTime = master.BreakEndTime;
            window.BreakMinutes = master.BreakMinutes;
            if (window.BreakMinutes <= 0 && master.BreakStartTime.HasValue && master.BreakEndTime.HasValue)
            {
                int mins = (int)(master.BreakEndTime.Value - master.BreakStartTime.Value).TotalMinutes;
                if (mins < 0)
                {
                    mins += 24 * 60;
                }

                window.BreakMinutes = Math.Max(0, mins);
            }

            return window;
        }

        public async Task<AttendanceStandardResult> ResolveStandardAsync(Guid? branchId, Guid? companyId, CancellationToken cancellationToken = default)
        {
            Guid? standardId = null;

            if (branchId.HasValue)
            {
                standardId = await _context.BranchEntities.AsNoTracking()
                    .Where(x => x.Id == branchId.Value)
                    .Select(x => x.TimeKeepingStandardId)
                    .FirstOrDefaultAsync(cancellationToken);
            }

            if (!standardId.HasValue && companyId.HasValue)
            {
                standardId = await _context.CompanyEntities.AsNoTracking()
                    .Where(x => x.Id == companyId.Value)
                    .Select(x => x.TimeKeepingStandardId)
                    .FirstOrDefaultAsync(cancellationToken);
            }

            if (standardId.HasValue)
            {
                TimeKeepingStandardEntity? std = await _context.TimeKeepingStandardEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == standardId.Value && !x.IsDeleted, cancellationToken);
                if (std != null)
                {
                    return ToStandardResult(std);
                }
            }

            if (companyId.HasValue)
            {
                TimeKeepingStandardEntity? companyStd = await _context.TimeKeepingStandardEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.IsActive && x.CompanyId == companyId)
                    .OrderBy(x => x.CreatedAt)
                    .FirstOrDefaultAsync(cancellationToken);
                if (companyStd != null)
                {
                    return ToStandardResult(companyStd);
                }
            }

            return new AttendanceStandardResult
            {
                AllowedRadiusMeters = 200,
                LateGraceMinutes = 0,
                EarlyLeaveGraceMinutes = 0,
                NightStartTime = new TimeSpan(22, 0, 0),
                NightEndTime = new TimeSpan(6, 0, 0),
            };
        }

        private static AttendanceStandardResult ToStandardResult(TimeKeepingStandardEntity std)
        {
            return new()
            {
                StandardId = std.Id,
                AllowedRadiusMeters = std.AllowedRadiusMeters > 0 ? std.AllowedRadiusMeters : 200,
                BlockMockedLocation = std.BlockMockedLocation,
                LateGraceMinutes = std.LateGraceMinutes,
                EarlyLeaveGraceMinutes = std.EarlyLeaveGraceMinutes,
                NightStartTime = std.NightStartTime,
                NightEndTime = std.NightEndTime,
            };
        }

        public double ValidateGeofence(double? siteLat, double? siteLng, double punchLat, double punchLng, int allowedRadiusMeters)
        {
            if (!siteLat.HasValue || !siteLng.HasValue)
            {
                throw new BusinessException(
                    "Chưa cấu hình tọa độ GPS (chi nhánh hoặc công ty). Vui lòng liên hệ Admin.");
            }

            double distance = GeoHelper.HaversineDistanceMeters(siteLat.Value, siteLng.Value, punchLat, punchLng);
            return distance > allowedRadiusMeters
                ? throw new BusinessException(
                    $"Bạn đang ngoài phạm vi chấm công ({distance:0}m / cho phép {allowedRadiusMeters}m).")
                : distance;
        }

        public async Task<bool> HasApprovedLeaveAsync(Guid employeeId, DateOnly workDate, CancellationToken cancellationToken = default)
        {
            var leaves = await _context.RegisterDayOffEntities.AsNoTracking()
                .Where(x =>
                    x.EmployeeId == employeeId
                    && !x.IsDeleted
                    && x.Status == DayOffStatus.APPROVED
                    && x.FromDate <= workDate
                    && x.ToDate >= workDate)
                .Select(x => new { x.Session, x.TotalDays })
                .ToListAsync(cancellationToken);
            return leaves.Any(x => x.Session == LeaveSession.FULL) || leaves.Sum(x => x.TotalDays) >= LeaveWindowHelper.WholeDay;
        }

        public async Task<HashSet<DateOnly>> GetWorkDatesAsync(
            EmployeeEntity employee, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
        {
            DateOnly joined = DateOnly.FromDateTime(employee.JoinDate);
            if (joined > from)
            {
                from = joined;
            }

            if (employee.ResignationDate.HasValue && DateOnly.FromDateTime(employee.ResignationDate.Value) < to)
            {
                to = DateOnly.FromDateTime(employee.ResignationDate.Value);
            }

            var schedules = await _context.WorkScheduledEmployeeEntities.AsNoTracking()
                .Where(x => x.EmployeeId == employee.Id && !x.IsDeleted && x.WorkDate >= from && x.WorkDate <= to)
                .Select(x => new { x.WorkDate, x.Note })
                .ToListAsync(cancellationToken);
            HashSet<DateOnly> dates = schedules
                .Where(x => x.Note == null || !x.Note.StartsWith(AttendanceScheduleSource.OvertimeNote, StringComparison.Ordinal))
                .Select(x => x.WorkDate)
                .ToHashSet();

            List<EmployeeWorkPatternEntity> patterns = await _context.EmployeeWorkPatternEntities.AsNoTracking()
                .Where(x => x.EmployeeId == employee.Id
                    && !x.IsDeleted
                    && x.IsActive
                    && x.PatternType == WorkPatternType.FIXED_WEEKLY
                    && x.EffectiveFrom <= to
                    && (x.EffectiveTo == null || x.EffectiveTo >= from))
                .OrderByDescending(x => x.EffectiveFrom)
                .ToListAsync(cancellationToken);
            bool hasPositionHours = employee.PositionId.HasValue && await (
                from p in _context.PositionEntities.AsNoTracking()
                join m in _context.PositionMasterEntities.AsNoTracking() on p.PositionMasterId equals m.Id
                where p.Id == employee.PositionId && !p.IsDeleted && !m.IsDeleted && m.HourWorkingStart != null && m.HourWorkingEnd != null
                select m.Id).AnyAsync(cancellationToken);

            for (DateOnly d = from; d <= to; d = d.AddDays(1))
            {
                EmployeeWorkPatternEntity? pattern = patterns.FirstOrDefault(x => WorkPatternHelper.IsEffectiveOn(x, d));
                if (pattern != null
                    ? WorkPatternHelper.IsWorkDay(pattern, d)
                    : hasPositionHours && d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                {
                    _ = dates.Add(d);
                }
            }

            return dates;
        }

        public async Task<(decimal Hours, decimal Days)> MeasureHourlyLeaveAsync(
            EmployeeEntity employee, DateOnly workDate, TimeSpan from, TimeSpan to, CancellationToken cancellationToken = default)
        {
            WorkWindowResult window = await ResolveShiftAsync(employee, workDate, cancellationToken);
            return window.IsScheduledWorkDay
                ? LeaveWindowHelper.Measure(window, from, to)
                : throw new BusinessException("Ngày này không phải ngày làm việc theo ca của bạn.");
        }

        public async Task RecomputeAsync(TimekeepingEntity record, CancellationToken cancellationToken = default)
        {
            EmployeeEntity employee = await ResolveEmployeeAsync(record.EmployeeId, cancellationToken);
            WorkWindowResult window = await ResolveWorkWindowAsync(employee, record.WorkDate, cancellationToken);
            AttendanceStandardResult standard = await ResolveStandardAsync(
                record.BranchId ?? window.BranchId ?? employee.BranchId, employee.CompanyId, cancellationToken);
            ComputeStatus(record, window, standard);
            await FinalizeOtAndNightAsync(record, window, standard, cancellationToken);
            record.UpdatedAt = DateTime.UtcNow;
        }

        public void ComputeStatus(TimekeepingEntity record, WorkWindowResult window, AttendanceStandardResult standard)
        {
            if (record.Status == AttendanceStatus.LEAVE)
            {
                record.OtMinutes = 0;
                record.NightMinutes = 0;
                return;
            }

            if (!record.CheckInAt.HasValue && !record.CheckOutAt.HasValue)
            {
                record.Status = AttendanceStatus.INCOMPLETE;
                record.LateMinutes = 0;
                record.EarlyMinutes = 0;
                record.WorkedMinutes = 0;
                record.OtMinutes = 0;
                record.NightMinutes = 0;
                return;
            }

            (DateTime expectedStart, DateTime expectedEnd) = ShiftUtc(record.WorkDate, window);

            if (record.CheckInAt.HasValue)
            {
                DateTime lateThreshold = expectedStart.AddMinutes(standard.LateGraceMinutes);
                record.LateMinutes = record.CheckInAt.Value > lateThreshold
                    ? Math.Max(0, (int)Math.Round((record.CheckInAt.Value - expectedStart).TotalMinutes))
                    : 0;
            }
            else
            {
                record.LateMinutes = 0;
            }

            if (record.CheckOutAt.HasValue)
            {
                DateTime earlyThreshold = expectedEnd.AddMinutes(-standard.EarlyLeaveGraceMinutes);
                record.EarlyMinutes = record.CheckOutAt.Value < earlyThreshold
                    ? Math.Max(0, (int)Math.Round((expectedEnd - record.CheckOutAt.Value).TotalMinutes))
                    : 0;
            }
            else
            {
                record.EarlyMinutes = 0;
            }

            if (record.CheckInAt.HasValue && record.CheckOutAt.HasValue)
            {
                record.WorkedMinutes = WorkedMinutesCalculator.Compute(
                    record.WorkDate,
                    record.CheckInAt.Value,
                    record.CheckOutAt.Value,
                    window);
                record.Status = record.LateMinutes > 0
                    ? AttendanceStatus.LATE
                    : record.EarlyMinutes > 0
                        ? AttendanceStatus.EARLY
                        : AttendanceStatus.ON_TIME;
            }
            else
            {
                record.WorkedMinutes = 0;
                record.OtMinutes = 0;
                record.NightMinutes = 0;
                record.Status = record.LateMinutes > 0 ? AttendanceStatus.LATE : AttendanceStatus.INCOMPLETE;
            }
        }

        public async Task FinalizeOtAndNightAsync(
            TimekeepingEntity record,
            WorkWindowResult window,
            AttendanceStandardResult standard,
            CancellationToken cancellationToken = default)
        {
            record.OtDayOffMinutes = 0;
            record.OtHolidayMinutes = 0;
            record.OtNightWeightedMinutes = 0;
            if (record.Status == AttendanceStatus.LEAVE
                || !record.CheckInAt.HasValue
                || !record.CheckOutAt.HasValue)
            {
                record.OtMinutes = 0;
                record.NightMinutes = 0;
                return;
            }

            DateTime inAt = NormalizeUtc(record.CheckInAt.Value);
            DateTime outAt = NormalizeUtc(record.CheckOutAt.Value);
            if (outAt <= inAt)
            {
                record.OtMinutes = 0;
                record.NightMinutes = 0;
                return;
            }

            List<OvertimeRequestEntity> approvedOt = await _context.OvertimeRequestEntities.AsNoTracking()
                .Where(x =>
                    x.EmployeeId == record.EmployeeId
                    && x.WorkDate == record.WorkDate
                    && !x.IsDeleted
                    && x.Status == OvertimeRequestStatus.Approved)
                .ToListAsync(cancellationToken);

            int otTotal = 0, otNight = 0;
            foreach (OvertimeRequestEntity? ot in approvedOt)
            {
                DateTime otStart = BusinessDateHelper.ToUtc(record.WorkDate, ot.FromTime);
                DateTime otEnd = BusinessDateHelper.ToUtc(record.WorkDate, ot.ToTime);
                if (otEnd <= otStart)
                {
                    otEnd = otEnd.AddDays(1);
                }

                int overlap = OverlapMinutes(inAt, outAt, otStart, otEnd);
                int cap = ot.ApprovedMinutes ?? ot.RequestedMinutes;
                if (cap > 0)
                {
                    overlap = Math.Min(overlap, cap);
                }

                otTotal += overlap;
                int night = NightMinutes(record.WorkDate, inAt > otStart ? inAt : otStart, outAt < otEnd ? outAt : otEnd, standard);
                night = Math.Min(night, overlap);
                otNight += night;
                if (ot.OtType == OvertimeType.Holiday)
                {
                    record.OtHolidayMinutes += overlap;
                    record.OtNightWeightedMinutes += night * 3m;
                }
                else if (ot.OtType == OvertimeType.DayOff)
                {
                    record.OtDayOffMinutes += overlap;
                    record.OtNightWeightedMinutes += night * 2m;
                }
                else
                {
                    // Ngày thường: đã làm thêm ban ngày trước đó thì phần đêm tính trên 150%, không thì trên 100%
                    record.OtNightWeightedMinutes += night * (overlap > night ? 1.5m : 1m);
                }
            }

            record.OtMinutes = Math.Max(0, otTotal);

            // Giờ đêm được trả thêm: phần trong ca (trừ nghỉ giữa ca) và phần tăng ca đã duyệt
            int shiftNight = 0;
            if (approvedOt.All(x => x.OtType is not (OvertimeType.DayOff or OvertimeType.Holiday)))
            {
                (DateTime shiftStart, DateTime shiftEnd) = ShiftUtc(record.WorkDate, window);
                DateTime from = inAt > shiftStart ? inAt : shiftStart;
                DateTime to = outAt < shiftEnd ? outAt : shiftEnd;
                shiftNight = NightMinutes(record.WorkDate, from, to, standard);
                if (shiftNight > 0 && window.BreakStartTime.HasValue && window.BreakEndTime.HasValue)
                {
                    DateTime breakStart = BusinessDateHelper.ToUtc(record.WorkDate, LeaveWindowHelper.Offset(window, window.BreakStartTime.Value));
                    DateTime breakEnd = BusinessDateHelper.ToUtc(record.WorkDate, LeaveWindowHelper.Offset(window, window.BreakEndTime.Value));
                    shiftNight -= NightMinutes(record.WorkDate, from > breakStart ? from : breakStart, to < breakEnd ? to : breakEnd, standard);
                }
            }

            record.NightMinutes = Math.Max(0, shiftNight + otNight);
        }

        private static (DateTime Start, DateTime End) ShiftUtc(DateOnly workDate, WorkWindowResult window)
        {
            DateTime start = BusinessDateHelper.ToUtc(workDate, window.StartTime);
            DateTime end = BusinessDateHelper.ToUtc(workDate, window.EndTime);
            return (start, window.IsOvernight || window.EndTime < window.StartTime ? end.AddDays(1) : end);
        }

        /// <summary>Số phút của khoảng thời gian rơi vào ba đêm quanh ngày công (đêm trước, đêm nay, đêm sau).</summary>
        private static int NightMinutes(DateOnly workDate, DateTime from, DateTime to, AttendanceStandardResult standard)
        {
            int total = 0;
            for (int day = -1; day <= 1; day++)
            {
                DateTime start = BusinessDateHelper.ToUtc(workDate.AddDays(day), standard.NightStartTime);
                DateTime end = BusinessDateHelper.ToUtc(workDate.AddDays(day), standard.NightEndTime);
                total += OverlapMinutes(from, to, start, end <= start ? end.AddDays(1) : end);
            }

            return total;
        }

        private static int OverlapMinutes(DateTime aStart, DateTime aEnd, DateTime bStart, DateTime bEnd)
        {
            DateTime start = aStart > bStart ? aStart : bStart;
            DateTime end = aEnd < bEnd ? aEnd : bEnd;
            return end <= start ? 0 : Math.Max(0, (int)Math.Floor((end - start).TotalSeconds / 60.0));
        }

        private static DateTime NormalizeUtc(DateTime value)
        {
            return value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            };
        }

        public async Task<TimekeepingEntity> GetOrCreateTodayRecordAsync(EmployeeEntity employee, DateOnly workDate, CancellationToken cancellationToken = default)
        {
            TimekeepingEntity? existing = await _context.TimekeepingEntities
                .FirstOrDefaultAsync(x => x.EmployeeId == employee.Id && x.WorkDate == workDate && !x.IsDeleted, cancellationToken);
            if (existing != null)
            {
                return existing;
            }

            WorkWindowResult window = await ResolveWorkWindowAsync(employee, workDate, cancellationToken);
            bool onLeave = await HasApprovedLeaveAsync(employee.Id, workDate, cancellationToken);

            TimekeepingEntity entity = new()
            {
                EmployeeId = employee.Id,
                CompanyId = employee.CompanyId,
                BranchId = window.BranchId ?? employee.BranchId,
                WorkDate = workDate,
                ShiftId = window.ShiftId,
                ShiftMasterId = window.ShiftMasterId,
                Status = onLeave ? AttendanceStatus.LEAVE : AttendanceStatus.INCOMPLETE,
                CreatedAt = DateTime.UtcNow,
                IsDeleted = false
            };

            _ = _context.TimekeepingEntities.Add(entity);
            _ = await _context.SaveChangesAsync(cancellationToken);
            return entity;
        }
    }
}
