using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.DTOs.Timekeeping;
using HrmApi.Application.Mappings;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Organization;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.MobileTimekeeping.Commands
{
    public class MobileCheckInCommand : MobilePunchRequest, IRequest<MobileTodayDto> { }

    public class MobileCheckInCommandHandler : IRequestHandler<MobileCheckInCommand, MobileTodayDto>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IAttendanceRuleService _rules;
        private readonly IActionLogService _actionLog;
        private readonly PunchGuard _guard;

        public MobileCheckInCommandHandler(
            IApplicationDbContext context,
            ICurrentUserService currentUser,
            IAttendanceRuleService rules,
            IActionLogService actionLog,
            PunchGuard guard)
        {
            _context = context;
            _currentUser = currentUser;
            _rules = rules;
            _actionLog = actionLog;
            _guard = guard;
        }

        public async Task<MobileTodayDto> Handle(MobileCheckInCommand request, CancellationToken cancellationToken)
        {
            Guid employeeId = await ResolveEmployeeIdAsync(cancellationToken);
            EmployeeEntity employee = await _rules.ResolveEmployeeAsync(employeeId, cancellationToken);
            DateTime punchedAt = OfflinePunch.ResolveTime(request.PunchedAt);
            DateOnly today = OfflinePunch.ToWorkDate(punchedAt);

            if (await _rules.HasApprovedLeaveAsync(employee.Id, today, cancellationToken))
            {
                throw new BusinessException("Bạn đang trong ngày nghỉ phép đã duyệt, không thể chấm công.");
            }

            TimekeepingEntity record = await _rules.GetOrCreateTodayRecordAsync(employee, today, cancellationToken);
            if (record.Status is AttendanceStatus.LEAVE or AttendanceStatus.ABSENT)
            {
                // Dòng ghi từ trước khi đơn nghỉ bị hủy, hoặc đơn chỉ nghỉ một phần ngày
                record.Status = AttendanceStatus.INCOMPLETE;
            }

            // Gửi lại đúng lượt đã lưu (mất mạng giữa chừng) thì coi như thành công
            bool replayed = request.PunchedAt.HasValue && record.CheckInAt == punchedAt;
            if (record.CheckInAt.HasValue && !replayed)
            {
                throw new BusinessException("Bạn đã chấm vào ca hôm nay.");
            }

            WorkWindowResult window = await _rules.ResolveWorkWindowAsync(employee, today, cancellationToken);
            if (!window.IsScheduledWorkDay)
            {
                throw new BusinessException(
                    "Hôm nay không phải ngày làm theo ca mặc định. Cần lịch ngày (ngoại lệ/OT) nếu muốn chấm công.");
            }

            Guid? branchId = window.BranchId ?? employee.BranchId;
            AttendanceStandardResult standard = await _rules.ResolveStandardAsync(branchId, employee.CompanyId, cancellationToken);
            (Guid? BranchId, string SiteName, double? Latitude, double? Longitude) = await PunchSiteResolver.ResolveAsync(_context, branchId, employee.CompanyId, cancellationToken);

            double distance = _rules.ValidateGeofence(
                Latitude, Longitude, request.Latitude, request.Longitude, standard.AllowedRadiusMeters);

            if (!replayed)
            {
                await _guard.CheckAsync(employee, today, punchedAt, true, request, standard.BlockMockedLocation, cancellationToken);
            }

            record.CheckInAt = punchedAt;
            OfflinePunch.AppendNote(record, request.PunchedAt, "vào", replayed);
            record.CheckInLatitude = request.Latitude;
            record.CheckInLongitude = request.Longitude;
            record.CheckInDistanceM = distance;
            record.BranchId = BranchId;
            record.CompanyId = employee.CompanyId;
            record.ShiftId = window.ShiftId;
            record.ShiftMasterId = window.ShiftMasterId;
            record.UpdatedAt = DateTime.UtcNow;

            _rules.ComputeStatus(record, window, standard);
            await _rules.FinalizeOtAndNightAsync(record, window, standard, cancellationToken);
            _ = await _context.SaveChangesAsync(cancellationToken);

            await _actionLog.LogActionAsync(
                ActionType.UPDATE,
                "TimekeepingEntity",
                record.Id,
                null,
                TimekeepingMapper.ToLogObject(record),
                "Mobile check-in");

            return TimekeepingMapper.ToTodayDto(record, today, false, window, SiteName, standard.AllowedRadiusMeters);
        }

        private async Task<Guid> ResolveEmployeeIdAsync(CancellationToken cancellationToken)
        {
            if (_currentUser.EmployeeId.HasValue && _currentUser.EmployeeId != Guid.Empty)
            {
                return _currentUser.EmployeeId.Value;
            }

            if (_currentUser.UserId.HasValue)
            {
                Guid? empId = await _context.EmployeeEntities.AsNoTracking()
                    .Where(x => x.UserId == _currentUser.UserId.Value && !x.IsDeleted)
                    .Select(x => (Guid?)x.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                if (empId.HasValue && empId != Guid.Empty)
                {
                    return empId.Value;
                }
            }

            if (!string.IsNullOrWhiteSpace(_currentUser.Username))
            {
                string identifier = _currentUser.Username.Trim().ToLowerInvariant();
                Guid? empId = await _context.EmployeeEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && ((x.Email != null && x.Email.ToLower() == identifier) || (x.CompanyEmail != null && x.CompanyEmail.ToLower() == identifier) || (x.Code != null && x.Code.ToLower() == identifier)))
                    .Select(x => (Guid?)x.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                if (empId.HasValue && empId != Guid.Empty)
                {
                    return empId.Value;
                }
            }

            throw new BusinessException("Tài khoản chưa gắn nhân viên. Không thể chấm công.");
        }
    }

    public class MobileCheckOutCommand : MobilePunchRequest, IRequest<MobileTodayDto> { }

    public class MobileCheckOutCommandHandler : IRequestHandler<MobileCheckOutCommand, MobileTodayDto>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IAttendanceRuleService _rules;
        private readonly IActionLogService _actionLog;
        private readonly PunchGuard _guard;

        public MobileCheckOutCommandHandler(
            IApplicationDbContext context,
            ICurrentUserService currentUser,
            IAttendanceRuleService rules,
            IActionLogService actionLog,
            PunchGuard guard)
        {
            _context = context;
            _currentUser = currentUser;
            _rules = rules;
            _actionLog = actionLog;
            _guard = guard;
        }

        public async Task<MobileTodayDto> Handle(MobileCheckOutCommand request, CancellationToken cancellationToken)
        {
            Guid employeeId = await ResolveEmployeeIdAsync(cancellationToken);
            EmployeeEntity employee = await _rules.ResolveEmployeeAsync(employeeId, cancellationToken);
            DateTime punchedAt = OfflinePunch.ResolveTime(request.PunchedAt);
            DateOnly today = OfflinePunch.ToWorkDate(punchedAt);

            TimekeepingEntity? record = await _context.TimekeepingEntities
                .FirstOrDefaultAsync(x => x.EmployeeId == employee.Id && x.WorkDate == today && !x.IsDeleted, cancellationToken);
            if (record?.CheckInAt == null
                && await FindOpenOvernightAsync(employee, today.AddDays(-1), punchedAt, cancellationToken) is { } overnight)
            {
                // Ca qua đêm: chấm ra sáng nay là của ngày công hôm qua
                record = overnight;
                today = overnight.WorkDate;
            }

            if (await _rules.HasApprovedLeaveAsync(employee.Id, today, cancellationToken))
            {
                throw new BusinessException("Bạn đang trong ngày nghỉ phép đã duyệt, không thể chấm công.");
            }

            if (record == null || !record.CheckInAt.HasValue)
            {
                throw new BusinessException("Bạn chưa chấm vào ca hôm nay.");
            }

            // Gửi lại đúng lượt đã lưu (mất mạng giữa chừng) thì coi như thành công
            bool replayed = request.PunchedAt.HasValue && record.CheckOutAt == punchedAt;
            if (record.CheckOutAt.HasValue && !replayed)
            {
                throw new BusinessException("Bạn đã chấm ra ca hôm nay.");
            }

            WorkWindowResult window = await _rules.ResolveWorkWindowAsync(employee, today, cancellationToken);
            Guid? branchId = record.BranchId ?? window.BranchId ?? employee.BranchId;
            AttendanceStandardResult standard = await _rules.ResolveStandardAsync(branchId, employee.CompanyId, cancellationToken);
            (Guid? BranchId, string SiteName, double? Latitude, double? Longitude) = await PunchSiteResolver.ResolveAsync(_context, branchId, employee.CompanyId, cancellationToken);

            double distance = _rules.ValidateGeofence(
                Latitude, Longitude, request.Latitude, request.Longitude, standard.AllowedRadiusMeters);

            if (!replayed)
            {
                await _guard.CheckAsync(employee, today, punchedAt, false, request, standard.BlockMockedLocation, cancellationToken);
            }

            record.CheckOutAt = punchedAt;
            OfflinePunch.AppendNote(record, request.PunchedAt, "ra", replayed);
            record.CheckOutLatitude = request.Latitude;
            record.CheckOutLongitude = request.Longitude;
            record.CheckOutDistanceM = distance;
            record.UpdatedAt = DateTime.UtcNow;

            _rules.ComputeStatus(record, window, standard);
            await _rules.FinalizeOtAndNightAsync(record, window, standard, cancellationToken);
            _ = await _context.SaveChangesAsync(cancellationToken);

            await _actionLog.LogActionAsync(
                ActionType.UPDATE,
                "TimekeepingEntity",
                record.Id,
                null,
                TimekeepingMapper.ToLogObject(record),
                "Mobile check-out");

            return TimekeepingMapper.ToTodayDto(record, today, false, window, SiteName, standard.AllowedRadiusMeters);
        }

        private async Task<TimekeepingEntity?> FindOpenOvernightAsync(
            EmployeeEntity employee, DateOnly workDate, DateTime punchedAt, CancellationToken cancellationToken)
        {
            TimekeepingEntity? record = await _context.TimekeepingEntities
                .FirstOrDefaultAsync(x => x.EmployeeId == employee.Id && x.WorkDate == workDate && !x.IsDeleted
                    && x.CheckInAt != null && (x.CheckOutAt == null || x.CheckOutAt == punchedAt), cancellationToken);
            if (record == null)
            {
                return null;
            }

            WorkWindowResult window = await _rules.ResolveWorkWindowAsync(employee, workDate, cancellationToken);
            return window.IsOvernight || window.EndTime < window.StartTime ? record : null;
        }

        private async Task<Guid> ResolveEmployeeIdAsync(CancellationToken cancellationToken)
        {
            if (_currentUser.EmployeeId.HasValue && _currentUser.EmployeeId != Guid.Empty)
            {
                return _currentUser.EmployeeId.Value;
            }

            if (_currentUser.UserId.HasValue)
            {
                Guid? empId = await _context.EmployeeEntities.AsNoTracking()
                    .Where(x => x.UserId == _currentUser.UserId.Value && !x.IsDeleted)
                    .Select(x => (Guid?)x.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                if (empId.HasValue && empId != Guid.Empty)
                {
                    return empId.Value;
                }
            }

            if (!string.IsNullOrWhiteSpace(_currentUser.Username))
            {
                string identifier = _currentUser.Username.Trim().ToLowerInvariant();
                Guid? empId = await _context.EmployeeEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && ((x.Email != null && x.Email.ToLower() == identifier) || (x.CompanyEmail != null && x.CompanyEmail.ToLower() == identifier) || (x.Code != null && x.Code.ToLower() == identifier)))
                    .Select(x => (Guid?)x.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                if (empId.HasValue && empId != Guid.Empty)
                {
                    return empId.Value;
                }
            }

            throw new BusinessException("Tài khoản chưa gắn nhân viên. Không thể chấm công.");
        }
    }

    /// <summary>
    /// Lượt chấm công gửi bù khi máy mất mạng. Giờ do điện thoại báo nên chỉ nhận trong 24 giờ và ghi chú lại để nhân sự đối chiếu.
    /// </summary>
    internal static class OfflinePunch
    {
        private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
        private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

        public static DateTime ResolveTime(DateTime? punchedAt)
        {
            DateTime now = DateTime.UtcNow;
            if (!punchedAt.HasValue)
            {
                return now;
            }

            // PostgreSQL lưu tới micro giây; cắt về giây để so sánh lượt gửi lại
            DateTime utc = punchedAt.Value.ToUniversalTime();
            utc = new DateTime(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
            return utc > now.Add(ClockSkew) || utc < now.Subtract(MaxAge)
                ? throw new BusinessException("Lượt chấm công lưu trên máy đã quá 24 giờ hoặc sai giờ. Vui lòng gửi khiếu nại công.")
                : utc;
        }

        public static DateOnly ToWorkDate(DateTime utc)
        {
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, BusinessDateHelper.TimeZone));
        }

        public static void AppendNote(TimekeepingEntity record, DateTime? punchedAt, string direction, bool replayed)
        {
            if (!punchedAt.HasValue || replayed)
            {
                return;
            }

            string note = $"Chấm {direction} khi mất mạng, gửi lúc {BusinessDateHelper.NowLocal:HH:mm dd/MM/yyyy}";
            record.Note = string.IsNullOrWhiteSpace(record.Note) ? note : $"{record.Note}; {note}";
        }
    }

    internal static class PunchSiteResolver
    {
        public static async Task<(Guid? BranchId, string SiteName, double? Latitude, double? Longitude)> ResolveAsync(
            IApplicationDbContext context,
            Guid? branchId,
            Guid? companyId,
            CancellationToken cancellationToken)
        {
            if (branchId.HasValue && branchId != Guid.Empty)
            {
                BranchEntity? branch = await context.BranchEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == branchId.Value && !x.IsDeleted, cancellationToken);
                if (branch != null && branch.Latitude.HasValue && branch.Longitude.HasValue)
                {
                    return (branch.Id, branch.Name, branch.Latitude, branch.Longitude);
                }
            }

            if (companyId.HasValue && companyId != Guid.Empty)
            {
                CompanyEntity? company = await context.CompanyEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == companyId.Value && !x.IsDeleted, cancellationToken);
                if (company != null && company.Latitude.HasValue && company.Longitude.HasValue)
                {
                    return (null, company.Name, company.Latitude, company.Longitude);
                }
            }

            throw new BusinessException(
                "Không xác định được điểm chấm công GPS. Gán chi nhánh có tọa độ hoặc cấu hình GPS trên công ty (mô hình độc lập).");
        }
    }
}
