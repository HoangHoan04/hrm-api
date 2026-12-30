using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.RegisterDayOffs.Commands
{
    public class CreateRegisterDayOffCommand : IRequest<Guid>
    {
        public Guid? EmployeeId { get; set; }
        public Guid? DayOffConfigId { get; set; }
        public DateOnly FromDate { get; set; }
        public DateOnly ToDate { get; set; }
        public LeaveSession Session { get; set; } = LeaveSession.FULL;

        /// <summary>Khung giờ nghỉ khi Session = HOURS.</summary>
        public TimeSpan? FromTime { get; set; }
        public TimeSpan? ToTime { get; set; }
        public string? Reason { get; set; }
        public string? AttachmentUrl { get; set; }
    }

    public class CreateRegisterDayOffCommandHandler : IRequestHandler<CreateRegisterDayOffCommand, Guid>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IWorkflowEngine _workflow;
        private readonly INotificationService _notificationService;
        private readonly IAttendanceRuleService _rules;

        public CreateRegisterDayOffCommandHandler(
            IApplicationDbContext context,
            ICurrentUserService currentUser,
            IWorkflowEngine workflow,
            INotificationService notificationService,
            IAttendanceRuleService rules)
        {
            _rules = rules;
            _context = context;
            _currentUser = currentUser;
            _workflow = workflow;
            _notificationService = notificationService;
        }

        public async Task<Guid> Handle(CreateRegisterDayOffCommand request, CancellationToken cancellationToken)
        {
            Guid employeeId = request.EmployeeId is { } eid && eid != Guid.Empty
                ? eid
                : await CurrentEmployeeHelper.ResolveAsync(_context, _currentUser, cancellationToken);

            Domain.Entities.Employee.EmployeeEntity employee = await _context.EmployeeEntities.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == employeeId && !x.IsDeleted, cancellationToken)
                ?? throw new BusinessException("Không tìm thấy nhân viên.");

            if (!employee.CompanyId.HasValue)
            {
                throw new BusinessException("Nhân viên chưa thuộc công ty.");
            }

            if (request.ToDate < request.FromDate)
            {
                throw new BusinessException("Ngày kết thúc phải >= ngày bắt đầu.");
            }

            if (request.Session != LeaveSession.FULL && request.FromDate != request.ToDate)
            {
                throw new BusinessException("Nghỉ nửa ngày hoặc theo giờ chỉ áp dụng khi Từ ngày = Đến ngày.");
            }

            if (request.Session == LeaveSession.HOURS && (!request.FromTime.HasValue || !request.ToTime.HasValue))
            {
                throw new BusinessException("Vui lòng chọn giờ bắt đầu và giờ kết thúc nghỉ.");
            }

            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                throw new BusinessException("Vui lòng nhập lý do nghỉ.");
            }

            DayOffConfigEntity? config = request.DayOffConfigId.HasValue
                ? await _context.DayOffConfigEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == request.DayOffConfigId && !x.IsDeleted && x.IsActive, cancellationToken)
                    ?? throw new BusinessException("Không tìm thấy cấu hình loại nghỉ.")
                : await _context.DayOffConfigEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.IsActive
                        && (x.CompanyId == null || x.CompanyId == employee.CompanyId))
                    .OrderByDescending(x => x.CompanyId.HasValue)
                    .ThenBy(x => x.CreatedAt)
                    .FirstOrDefaultAsync(cancellationToken)
                    ?? throw new BusinessException("Chưa cấu hình loại nghỉ. Vui lòng chọn DayOffConfig.");
            if (request.Session == LeaveSession.HOURS && !config.AllowHourly)
            {
                throw new BusinessException("Loại nghỉ này không cho nghỉ theo giờ.");
            }

            if (config.DeductBalance && request.FromDate.Year != request.ToDate.Year)
            {
                throw new BusinessException("Đơn vắt qua hai năm trừ vào hai quỹ phép khác nhau. Vui lòng tách thành hai đơn, mỗi năm một đơn.");
            }

            if (config.RequireAttachment && string.IsNullOrWhiteSpace(request.AttachmentUrl))
            {
                throw new BusinessException("Loại nghỉ này bắt buộc đính kèm giấy tờ.");
            }

            if (config.MinNoticeDays > 0)
            {
                DateOnly today = BusinessDateHelper.Today();
                DateOnly minFrom = today.AddDays(config.MinNoticeDays);
                if (request.FromDate < minFrom)
                {
                    throw new BusinessException($"Phải đăng ký trước ít nhất {config.MinNoticeDays} ngày.");
                }
            }

            decimal totalDays = await LeaveDayCalculator.CountWorkingDaysAsync(
                _context, request.FromDate, request.ToDate, employee.CompanyId, request.Session, cancellationToken);

            if (totalDays <= 0)
            {
                throw new BusinessException("Khoảng ngày chọn không có ngày làm việc (cuối tuần/ngày lễ).");
            }

            decimal? totalHours = null;
            if (request.Session == LeaveSession.HOURS)
            {
                (decimal hours, decimal days) = await _rules.MeasureHourlyLeaveAsync(
                    employee, request.FromDate, request.FromTime!.Value, request.ToTime!.Value, cancellationToken);
                totalHours = hours;
                totalDays = Math.Min(totalDays, days);
            }

            if (config.MaxDaysPerRequest.HasValue && totalDays > config.MaxDaysPerRequest.Value)
            {
                throw new BusinessException($"Vượt số ngày tối đa mỗi đơn ({config.MaxDaysPerRequest:0.##}).");
            }

            List<RegisterDayOffEntity> others = await _context.RegisterDayOffEntities.AsNoTracking()
                .Where(x =>
                    x.EmployeeId == employeeId &&
                    !x.IsDeleted &&
                    (x.Status == DayOffStatus.PENDING || x.Status == DayOffStatus.APPROVED) &&
                    x.FromDate <= request.ToDate &&
                    x.ToDate >= request.FromDate)
                .ToListAsync(cancellationToken);
            if (await OverlapsAsync(employee, request, others, cancellationToken))
            {
                throw new BusinessException("Khoảng ngày nghỉ bị trùng với đơn khác đang chờ/đã duyệt.");
            }

            await LeaveBalanceHelper.EnsureBalanceAsync(_context, employeeId, config, totalDays, request.FromDate, cancellationToken);

            Guid? requestedApproverId = await LeaveApproverResolver.ResolveAsync(_context, employeeId, cancellationToken);

            RegisterDayOffEntity entity = new()
            {
                EmployeeId = employeeId,
                CompanyId = employee.CompanyId,
                BranchId = employee.BranchId,
                DayOffConfigId = config.Id,
                FromDate = request.FromDate,
                ToDate = request.ToDate,
                Session = request.Session,
                TotalDays = totalDays,
                FromTime = request.Session == LeaveSession.HOURS ? request.FromTime : null,
                ToTime = request.Session == LeaveSession.HOURS ? request.ToTime : null,
                TotalHours = totalHours,
                Reason = request.Reason.Trim(),
                AttachmentUrl = string.IsNullOrWhiteSpace(request.AttachmentUrl) ? null : request.AttachmentUrl.Trim(),
                Status = DayOffStatus.PENDING,
                RequestedApproverId = requestedApproverId,
                CreatedBy = _currentUser.UserId ?? employeeId,
                CreatedAt = DateTime.UtcNow,
            };

            _ = _context.RegisterDayOffEntities.Add(entity);
            _ = await _context.SaveChangesAsync(cancellationToken);

            _ = await _workflow.StartAsync(
                Domain.Enums.WorkflowEntityType.Leave, entity.Id, entity.CompanyId, cancellationToken);

            _ = await _notificationService.NotifyAdminsAndApproverAsync(
                approverEmployeeId: requestedApproverId,
                title: "Đơn xin nghỉ phép mới",
                content: $"Nhân viên {employee.FullName ?? employee.Code} vừa gửi đơn xin nghỉ phép ({LeaveText.Describe(entity)}).",
                type: NotificationType.Leave,
                severity: NotificationSeverity.Info,
                targetUrl: "/operate-manager/time-attendance/leave",
                targetType: "LEAVE_REQUEST",
                targetId: entity.Id,
                companyId: entity.CompanyId,
                senderId: _currentUser.UserId,
                cancellationToken: cancellationToken);

            return entity.Id;
        }

        /// <summary>Hai đơn một phần ngày trong cùng ngày chỉ trùng khi khung giờ chồng lên nhau.</summary>
        private async Task<bool> OverlapsAsync(
            Domain.Entities.Employee.EmployeeEntity employee,
            CreateRegisterDayOffCommand request,
            List<RegisterDayOffEntity> others,
            CancellationToken cancellationToken)
        {
            if (others.Count == 0)
            {
                return false;
            }

            if (request.Session == LeaveSession.FULL || others.Any(x => x.Session == LeaveSession.FULL))
            {
                return true;
            }

            if (request.Session is LeaveSession.AM or LeaveSession.PM
                && others.All(x => x.Session is LeaveSession.AM or LeaveSession.PM))
            {
                return others.Any(x => x.Session == request.Session);
            }

            WorkWindowResult shift = await _rules.ResolveShiftAsync(employee, request.FromDate, cancellationToken);
            (TimeSpan from, TimeSpan to) = LeaveWindowHelper.Range(shift, request.Session, request.FromTime, request.ToTime);
            return others.Any(x =>
            {
                (TimeSpan otherFrom, TimeSpan otherTo) = LeaveWindowHelper.Range(shift, x.Session, x.FromTime, x.ToTime);
                return from < otherTo && otherFrom < to;
            });
        }
    }

    internal static class LeaveText
    {
        /// <summary>Mô tả thời gian nghỉ để ghi trong thông báo.</summary>
        public static string Describe(RegisterDayOffEntity leave)
        {
            return leave.Session switch
            {
                LeaveSession.HOURS => $"{leave.FromTime:hh\\:mm} đến {leave.ToTime:hh\\:mm} ngày {leave.FromDate:dd/MM/yyyy}, {leave.TotalHours:0.##} giờ",
                LeaveSession.AM => $"buổi sáng {leave.FromDate:dd/MM/yyyy}, {leave.TotalDays:0.##} ngày",
                LeaveSession.PM => $"buổi chiều {leave.FromDate:dd/MM/yyyy}, {leave.TotalDays:0.##} ngày",
                _ => $"{leave.FromDate:dd/MM/yyyy} - {leave.ToDate:dd/MM/yyyy}, {leave.TotalDays:0.##} ngày",
            };
        }
    }

    public class ApproveRegisterDayOffCommand : IRequest<bool>
    {
        public Guid Id { get; set; }
        public string? ApproverNote { get; set; }
        public bool AsAdmin { get; set; } = true;
    }

    public class ApproveRegisterDayOffCommandHandler : IRequestHandler<ApproveRegisterDayOffCommand, bool>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IWorkflowEngine _workflow;
        private readonly INotificationService _notificationService;
        private readonly IWebhookDeliveryService _webhooks;
        private readonly IAttendanceRuleService _rules;

        public ApproveRegisterDayOffCommandHandler(
            IApplicationDbContext context,
            ICurrentUserService currentUser,
            IWorkflowEngine workflow,
            INotificationService notificationService,
            IWebhookDeliveryService webhooks,
            IAttendanceRuleService rules)
        {
            _rules = rules;
            _context = context;
            _currentUser = currentUser;
            _workflow = workflow;
            _notificationService = notificationService;
            _webhooks = webhooks;
        }

        public async Task<bool> Handle(ApproveRegisterDayOffCommand request, CancellationToken cancellationToken)
        {
            RegisterDayOffEntity? entity = await _context.RegisterDayOffEntities
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            if (entity == null)
            {
                return false;
            }

            if (entity.Status != DayOffStatus.PENDING)
            {
                throw new BusinessException("Chỉ có thể duyệt đơn đang chờ duyệt.");
            }

            Guid? actorEmployeeId = _currentUser.EmployeeId;
            await EnsureCanDecideAsync(_context, entity, actorEmployeeId, request.AsAdmin, cancellationToken);

            if (entity.DayOffConfigId.HasValue)
            {
                DayOffConfigEntity? config = await _context.DayOffConfigEntities.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == entity.DayOffConfigId && !x.IsDeleted, cancellationToken);
                if (config != null)
                {
                    decimal remaining = await LeaveBalanceHelper.GetRemainingAsync(
                        _context, entity.EmployeeId, config, entity.FromDate, entity.Id, cancellationToken);
                    if (config.DeductBalance && entity.TotalDays > remaining)
                    {
                        throw new BusinessException(
                             $"Không đủ quỹ phép (còn {remaining:0.##}, yêu cầu {entity.TotalDays:0.##}).");
                    }
                }
            }

            if (!await _workflow.DecideAsync(WorkflowEntityType.Leave, entity.Id, approve: true, request.ApproverNote, cancellationToken))
            {
                return true;
            }

            entity.Status = DayOffStatus.APPROVED;
            entity.ApproverId = actorEmployeeId;
            entity.ApprovedAt = DateTime.UtcNow;
            entity.ApproverNote = string.IsNullOrWhiteSpace(request.ApproverNote) ? null : request.ApproverNote.Trim();
            entity.UpdatedBy = _currentUser.UserId ?? actorEmployeeId;
            entity.UpdatedAt = DateTime.UtcNow;

            await LeaveBalanceHelper.ApplyApprovedUsageAsync(_context, entity, cancellationToken);
            if (entity.Session == LeaveSession.FULL)
            {
                await SyncTimekeepingLeaveAsync(_context, entity, overwritePunches: false, cancellationToken);
            }

            _ = await _context.SaveChangesAsync(cancellationToken);
            if (entity.Session != LeaveSession.FULL)
            {
                await LeaveAttendance.RecomputeDayAsync(_context, _rules, entity, cancellationToken);
            }

            _ = await _notificationService.CreateNotifyForEmployeeAsync(
                employeeId: entity.EmployeeId,
                title: "Đơn xin nghỉ phép đã được duyệt",
                content: $"Đơn xin nghỉ phép ({LeaveText.Describe(entity)}) của bạn đã được phê duyệt.",
                type: NotificationType.Leave,
                severity: NotificationSeverity.Success,
                targetUrl: "/operate-manager/time-attendance/leave",
                targetType: "LEAVE_REQUEST",
                targetId: entity.Id,
                senderId: _currentUser.UserId,
                cancellationToken: cancellationToken);

            await _webhooks.PublishAsync(
                WebhookEventTypes.LeaveDecided,
                new { entity.Id, entity.EmployeeId, entity.FromDate, entity.ToDate, entity.TotalDays, Status = entity.Status.ToString(), entity.ApproverNote },
                cancellationToken);

            return true;
        }

        internal static async Task EnsureCanDecideAsync(
            IApplicationDbContext context,
            RegisterDayOffEntity entity,
            Guid? actorEmployeeId,
            bool asAdminFallback,
            CancellationToken cancellationToken)
        {
            if (!actorEmployeeId.HasValue || actorEmployeeId == Guid.Empty)
            {
                if (asAdminFallback)
                {
                    return;
                }

                throw new BusinessException("Tài khoản chưa gắn nhân viên.");
            }

            if (entity.RequestedApproverId.HasValue && entity.RequestedApproverId == actorEmployeeId)
            {
                return;
            }

            Guid? currentResolver = await LeaveApproverResolver.ResolveAsync(context, entity.EmployeeId, cancellationToken);
            if (currentResolver.HasValue && currentResolver == actorEmployeeId)
            {
                return;
            }

            if (asAdminFallback)
            {
                return;
            }

            throw new BusinessException("Bạn không có quyền duyệt đơn này.");
        }

        internal static async Task SyncTimekeepingLeaveAsync(
            IApplicationDbContext context,
            RegisterDayOffEntity leave,
            bool overwritePunches,
            CancellationToken cancellationToken)
        {
            List<DateOnly> dates = await LeaveDayCalculator.GetWorkingDatesAsync(
                context, leave.FromDate, leave.ToDate, leave.CompanyId, cancellationToken);

            foreach (DateOnly d in dates)
            {
                TimekeepingEntity? existing = await context.TimekeepingEntities
                    .FirstOrDefaultAsync(x =>
                        x.EmployeeId == leave.EmployeeId &&
                        x.WorkDate == d &&
                        !x.IsDeleted, cancellationToken);

                if (existing != null)
                {
                    bool hasPunch = existing.CheckInAt != null || existing.CheckOutAt != null;
                    if (hasPunch && !overwritePunches)
                    {
                        if (string.IsNullOrWhiteSpace(existing.Note))
                        {
                            existing.Note = "Có đơn nghỉ đã duyệt";
                        }

                        existing.UpdatedAt = DateTime.UtcNow;
                        existing.UpdatedBy = leave.UpdatedBy;
                        continue;
                    }

                    existing.Status = AttendanceStatus.LEAVE;
                    existing.UpdatedAt = DateTime.UtcNow;
                    existing.UpdatedBy = leave.UpdatedBy;
                }
                else
                {
                    _ = context.TimekeepingEntities.Add(new TimekeepingEntity
                    {
                        EmployeeId = leave.EmployeeId,
                        CompanyId = leave.CompanyId,
                        BranchId = leave.BranchId,
                        WorkDate = d,
                        Status = AttendanceStatus.LEAVE,
                        CreatedBy = leave.UpdatedBy ?? Guid.Empty,
                        CreatedAt = DateTime.UtcNow,
                    });
                }
            }
        }
    }

    public class RejectRegisterDayOffCommand : IRequest<bool>
    {
        public Guid Id { get; set; }
        public string? ApproverNote { get; set; }
        public bool AsAdmin { get; set; } = true;
    }

    public class RejectRegisterDayOffCommandHandler : IRequestHandler<RejectRegisterDayOffCommand, bool>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IWorkflowEngine _workflow;
        private readonly INotificationService _notificationService;
        private readonly IWebhookDeliveryService _webhooks;

        public RejectRegisterDayOffCommandHandler(
            IApplicationDbContext context,
            ICurrentUserService currentUser,
            IWorkflowEngine workflow,
            INotificationService notificationService,
            IWebhookDeliveryService webhooks)
        {
            _context = context;
            _currentUser = currentUser;
            _workflow = workflow;
            _notificationService = notificationService;
            _webhooks = webhooks;
        }

        public async Task<bool> Handle(RejectRegisterDayOffCommand request, CancellationToken cancellationToken)
        {
            RegisterDayOffEntity? entity = await _context.RegisterDayOffEntities
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            if (entity == null)
            {
                return false;
            }

            if (entity.Status != DayOffStatus.PENDING)
            {
                throw new BusinessException("Chỉ có thể từ chối đơn đang chờ duyệt.");
            }

            if (string.IsNullOrWhiteSpace(request.ApproverNote))
            {
                throw new BusinessException("Vui lòng nhập lý do từ chối.");
            }

            await ApproveRegisterDayOffCommandHandler.EnsureCanDecideAsync(
                _context, entity, _currentUser.EmployeeId, request.AsAdmin, cancellationToken);

            _ = await _workflow.DecideAsync(WorkflowEntityType.Leave, entity.Id, approve: false, request.ApproverNote, cancellationToken);

            entity.Status = DayOffStatus.REJECTED;
            entity.ApproverId = _currentUser.EmployeeId;
            entity.ApprovedAt = DateTime.UtcNow;
            entity.ApproverNote = request.ApproverNote.Trim();
            entity.UpdatedBy = _currentUser.UserId ?? _currentUser.EmployeeId;
            entity.UpdatedAt = DateTime.UtcNow;
            _ = await _context.SaveChangesAsync(cancellationToken);

            _ = await _notificationService.CreateNotifyForEmployeeAsync(
                employeeId: entity.EmployeeId,
                title: "Đơn xin nghỉ phép bị từ chối",
                content: $"Đơn xin nghỉ phép ({LeaveText.Describe(entity)}) của bạn đã bị từ chối. Lý do: {request.ApproverNote}",
                type: NotificationType.Leave,
                severity: NotificationSeverity.Danger,
                targetUrl: "/operate-manager/time-attendance/leave",
                targetType: "LEAVE_REQUEST",
                targetId: entity.Id,
                senderId: _currentUser.UserId,
                cancellationToken: cancellationToken);

            await _webhooks.PublishAsync(
                WebhookEventTypes.LeaveDecided,
                new { entity.Id, entity.EmployeeId, entity.FromDate, entity.ToDate, entity.TotalDays, Status = entity.Status.ToString(), entity.ApproverNote },
                cancellationToken);

            return true;
        }
    }

    public class CancelRegisterDayOffCommand : IRequest<bool>
    {
        public Guid Id { get; set; }
        public bool AsAdmin { get; set; }
        public string? CancelReason { get; set; }
    }

    public class CancelRegisterDayOffCommandHandler : IRequestHandler<CancelRegisterDayOffCommand, bool>
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly IWorkflowEngine _workflow;
        private readonly IAttendanceRuleService _rules;

        public CancelRegisterDayOffCommandHandler(
            IApplicationDbContext context, ICurrentUserService currentUser, IWorkflowEngine workflow, IAttendanceRuleService rules)
        {
            _rules = rules;
            _context = context;
            _currentUser = currentUser;
            _workflow = workflow;
        }

        public async Task<bool> Handle(CancelRegisterDayOffCommand request, CancellationToken cancellationToken)
        {
            RegisterDayOffEntity? entity = await _context.RegisterDayOffEntities
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            if (entity == null)
            {
                return false;
            }

            Guid? actorEmployeeId = _currentUser.EmployeeId;
            if (!request.AsAdmin)
            {
                Guid employeeId = await CurrentEmployeeHelper.ResolveAsync(_context, _currentUser, cancellationToken);
                if (entity.EmployeeId != employeeId)
                {
                    throw new BusinessException("Bạn không có quyền hủy đơn này.");
                }

                if (entity.Status != DayOffStatus.PENDING)
                {
                    throw new BusinessException("Chỉ có thể hủy đơn đang chờ duyệt.");
                }
            }
            else
            {
                if (entity.Status is not (DayOffStatus.PENDING or DayOffStatus.APPROVED))
                {
                    throw new BusinessException("Chỉ có thể hủy đơn đang chờ duyệt hoặc đã duyệt.");
                }

                if (entity.Status == DayOffStatus.APPROVED && entity.FromDate < BusinessDateHelper.Today())
                {
                    throw new BusinessException("Không thể hủy đơn đã duyệt có ngày bắt đầu trong quá khứ.");
                }

                if (string.IsNullOrWhiteSpace(request.CancelReason))
                {
                    throw new BusinessException("Vui lòng nhập lý do hủy.");
                }
            }

            bool wasApproved = entity.Status == DayOffStatus.APPROVED;
            entity.Status = DayOffStatus.CANCELLED;
            await _workflow.CancelAsync(WorkflowEntityType.Leave, entity.Id, cancellationToken);
            entity.CancelReason = string.IsNullOrWhiteSpace(request.CancelReason) ? null : request.CancelReason.Trim();
            entity.UpdatedBy = _currentUser.UserId ?? actorEmployeeId;
            entity.UpdatedAt = DateTime.UtcNow;

            if (wasApproved)
            {
                await LeaveBalanceHelper.RevertApprovedUsageAsync(_context, entity, cancellationToken);
                await ClearTimekeepingLeaveAsync(entity, cancellationToken);
            }

            _ = await _context.SaveChangesAsync(cancellationToken);
            if (wasApproved)
            {
                await LeaveAttendance.RecomputeDayAsync(_context, _rules, entity, cancellationToken);
            }

            return true;
        }

        private async Task ClearTimekeepingLeaveAsync(RegisterDayOffEntity leave, CancellationToken cancellationToken)
        {
            List<DateOnly> dates = await LeaveDayCalculator.GetWorkingDatesAsync(
                _context, leave.FromDate, leave.ToDate, leave.CompanyId, cancellationToken);

            List<TimekeepingEntity> rows = await _context.TimekeepingEntities
                .Where(x =>
                    x.EmployeeId == leave.EmployeeId &&
                    dates.Contains(x.WorkDate) &&
                    x.Status == AttendanceStatus.LEAVE &&
                    !x.IsDeleted)
                .ToListAsync(cancellationToken);

            foreach (TimekeepingEntity row in rows)
            {
                if (row.CheckInAt == null && row.CheckOutAt == null)
                {
                    row.IsDeleted = true;
                    row.UpdatedAt = DateTime.UtcNow;
                    row.UpdatedBy = leave.UpdatedBy;
                }
                else
                {
                    row.Status = AttendanceStatus.INCOMPLETE;
                    row.UpdatedAt = DateTime.UtcNow;
                    row.UpdatedBy = leave.UpdatedBy;
                }
            }
        }
    }

    internal static class LeaveAttendance
    {
        /// <summary>Tính lại công của những ngày đã chấm nằm trong đơn, vì giờ phải có mặt đã đổi.</summary>
        public static async Task RecomputeDayAsync(
            IApplicationDbContext context, IAttendanceRuleService rules, RegisterDayOffEntity leave, CancellationToken cancellationToken)
        {
            List<TimekeepingEntity> records = await context.TimekeepingEntities
                .Where(x => x.EmployeeId == leave.EmployeeId
                    && !x.IsDeleted
                    && x.WorkDate >= leave.FromDate
                    && x.WorkDate <= leave.ToDate
                    && (x.CheckInAt != null || x.CheckOutAt != null))
                .ToListAsync(cancellationToken);
            foreach (TimekeepingEntity record in records)
            {
                await rules.RecomputeAsync(record, cancellationToken);
            }

            _ = await context.SaveChangesAsync(cancellationToken);
        }
    }

    internal static class CurrentEmployeeHelper
    {
        public static async Task<Guid> ResolveAsync(
            IApplicationDbContext context,
            ICurrentUserService currentUser,
            CancellationToken cancellationToken)
        {
            if (currentUser.EmployeeId.HasValue && currentUser.EmployeeId != Guid.Empty)
            {
                return currentUser.EmployeeId.Value;
            }

            if (currentUser.UserId.HasValue)
            {
                Guid? empId = await context.EmployeeEntities.AsNoTracking()
                    .Where(x => x.UserId == currentUser.UserId.Value && !x.IsDeleted)
                    .Select(x => (Guid?)x.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                if (empId.HasValue && empId != Guid.Empty)
                {
                    return empId.Value;
                }
            }

            if (!string.IsNullOrWhiteSpace(currentUser.Username))
            {
                string identifier = currentUser.Username.Trim().ToLowerInvariant();
                Guid? empId = await context.EmployeeEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && ((x.Email != null && x.Email.ToLower() == identifier) || (x.CompanyEmail != null && x.CompanyEmail.ToLower() == identifier) || (x.Code != null && x.Code.ToLower() == identifier)))
                    .Select(x => (Guid?)x.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                if (empId.HasValue && empId != Guid.Empty)
                {
                    return empId.Value;
                }
            }

            throw new BusinessException("Tài khoản chưa gắn nhân viên.");
        }
    }
}
