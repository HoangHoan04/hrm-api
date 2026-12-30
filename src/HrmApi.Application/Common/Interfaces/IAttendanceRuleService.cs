using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;

namespace HrmApi.Application.Common.Interfaces
{
    public class WorkWindowResult
    {
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }
        public TimeSpan? BreakStartTime { get; set; }
        public TimeSpan? BreakEndTime { get; set; }
        public int BreakMinutes { get; set; }
        public Guid? ShiftMasterId { get; set; }
        public Guid? ShiftId { get; set; }
        public Guid? BranchId { get; set; }
        public bool IsOvernight { get; set; }
        public string Source { get; set; } = AttendanceScheduleSource.WorkPattern;
        public bool IsScheduledWorkDay { get; set; } = true;

        /// <summary>Các khoảng nghỉ phép giữa ca, tính từ đầu ngày công (từ 24 giờ trở lên là ngày hôm sau).</summary>
        public List<(TimeSpan From, TimeSpan To)> LeaveBreaks { get; } = [];
    }

    public class AttendanceStandardResult
    {
        public Guid? StandardId { get; set; }
        public int AllowedRadiusMeters { get; set; } = 200;
        public bool BlockMockedLocation { get; set; } = true;
        public int LateGraceMinutes { get; set; }
        public int EarlyLeaveGraceMinutes { get; set; }
        public TimeSpan NightStartTime { get; set; } = new(22, 0, 0);
        public TimeSpan NightEndTime { get; set; } = new(6, 0, 0);
    }

    public interface IAttendanceRuleService
    {
        Task<EmployeeEntity> ResolveEmployeeAsync(Guid employeeId, CancellationToken cancellationToken = default);

        Task<WorkWindowResult> ResolveWorkWindowAsync(EmployeeEntity employee, DateOnly workDate, CancellationToken cancellationToken = default);

        /// <summary>Ca của ngày, chưa tính đơn nghỉ một phần ngày.</summary>
        Task<WorkWindowResult> ResolveShiftAsync(EmployeeEntity employee, DateOnly workDate, CancellationToken cancellationToken = default);

        Task<AttendanceStandardResult> ResolveStandardAsync(Guid? branchId, Guid? companyId, CancellationToken cancellationToken = default);

        double ValidateGeofence(double? branchLat, double? branchLng, double punchLat, double punchLng, int allowedRadiusMeters);

        Task<bool> HasApprovedLeaveAsync(Guid employeeId, DateOnly workDate, CancellationToken cancellationToken = default);

        /// <summary>
        /// Các ngày nhân viên phải làm trong khoảng, theo lịch ngày, ca mặc định hoặc giờ làm của vị trí.
        /// Không gồm lịch tự tạo từ đơn tăng ca và ngày ngoài thời gian làm việc.
        /// </summary>
        Task<HashSet<DateOnly>> GetWorkDatesAsync(EmployeeEntity employee, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

        /// <summary>Quy khung giờ xin nghỉ ra số giờ trong ca và phần của một ngày công.</summary>
        Task<(decimal Hours, decimal Days)> MeasureHourlyLeaveAsync(EmployeeEntity employee, DateOnly workDate, TimeSpan from, TimeSpan to, CancellationToken cancellationToken = default);

        /// <summary>Tính lại trạng thái, tăng ca và giờ đêm sau khi đơn nghỉ hoặc giờ chấm thay đổi.</summary>
        Task RecomputeAsync(TimekeepingEntity record, CancellationToken cancellationToken = default);

        void ComputeStatus(TimekeepingEntity record, WorkWindowResult window, AttendanceStandardResult standard);

        Task FinalizeOtAndNightAsync(
            TimekeepingEntity record,
            WorkWindowResult window,
            AttendanceStandardResult standard,
            CancellationToken cancellationToken = default);

        Task<TimekeepingEntity> GetOrCreateTodayRecordAsync(EmployeeEntity employee, DateOnly workDate, CancellationToken cancellationToken = default);
    }
}
