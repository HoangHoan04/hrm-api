using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.DTOs.Workflow;
using HrmApi.Domain.Entities.Workflow;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmApi.Application.Common.Services
{
    public class WorkflowEngine : IWorkflowEngine
    {
        private readonly IApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly INotificationService _notifications;
        private readonly IDataScopeService _dataScope;
        private readonly ILogger<WorkflowEngine> _logger;

        public WorkflowEngine(
            IApplicationDbContext context,
            ICurrentUserService currentUser,
            INotificationService notifications,
            IDataScopeService dataScope,
            ILogger<WorkflowEngine> logger)
        {
            _context = context;
            _currentUser = currentUser;
            _notifications = notifications;
            _dataScope = dataScope;
            _logger = logger;
        }

        public async Task<Guid?> StartAsync(
            string entityType,
            Guid entityId,
            Guid? companyId = null,
            CancellationToken cancellationToken = default)
        {
            string type = NormalizeEntityType(entityType);
            if (string.IsNullOrEmpty(type) || entityId == Guid.Empty)
            {
                return null;
            }

            bool alreadyRunning = await _context.WorkflowInstanceEntities.AsNoTracking()
                .AnyAsync(x =>
                    !x.IsDeleted
                    && x.EntityType == type
                    && x.EntityId == entityId
                    && x.Status == WorkflowInstanceStatus.Running,
                    cancellationToken);
            if (alreadyRunning)
            {
                return null;
            }

            WorkflowDefinitionEntity? definition = await ResolveActiveDefinitionAsync(type, companyId, cancellationToken);
            if (definition == null)
            {
                return null;
            }

            List<WorkflowStepEntity> steps = await _context.WorkflowStepEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.DefinitionId == definition.Id)
                .OrderBy(x => x.StepOrder)
                .ToListAsync(cancellationToken);
            if (steps.Count == 0)
            {
                _logger.LogWarning("Workflow definition {Code} has no steps; skip start.", definition.Code);
                return null;
            }

            WorkflowStepEntity first = steps[0];
            Guid? subjectEmployeeId = await ResolveSubjectEmployeeIdAsync(type, entityId, cancellationToken);
            Guid? assigneeId = await ResolveAssigneeAsync(first, subjectEmployeeId, cancellationToken);

            DateTime now = DateTime.UtcNow;
            WorkflowInstanceEntity instance = new()
            {
                DefinitionId = definition.Id,
                EntityType = type,
                EntityId = entityId,
                Status = WorkflowInstanceStatus.Running,
                CurrentStepOrder = first.StepOrder,
                StartedAt = now,
                CreatedAt = now,
            };
            _ = _context.WorkflowInstanceEntities.Add(instance);

            _ = _context.WorkflowTaskEntities.Add(new WorkflowTaskEntity
            {
                InstanceId = instance.Id,
                StepOrder = first.StepOrder,
                AssigneeEmployeeId = assigneeId,
                Status = WorkflowTaskStatus.Pending,
                CreatedAt = now,
            });

            _ = await _context.SaveChangesAsync(cancellationToken);
            return instance.Id;
        }

        public async Task<bool> DecideAsync(
            string entityType,
            Guid entityId,
            bool approve,
            string? note,
            CancellationToken cancellationToken = default)
        {
            string type = NormalizeEntityType(entityType);
            WorkflowInstanceEntity? instance = await _context.WorkflowInstanceEntities
                .Where(x => !x.IsDeleted
                    && x.EntityType == type
                    && x.EntityId == entityId
                    && x.Status == WorkflowInstanceStatus.Running)
                .OrderByDescending(x => x.StartedAt)
                .FirstOrDefaultAsync(cancellationToken);
            if (instance == null)
            {
                await EnsureCanDecideDirectlyAsync(type, entityId, approve, cancellationToken);
                return true;
            }

            WorkflowTaskEntity task = await _context.WorkflowTaskEntities
                .Where(x => !x.IsDeleted
                    && x.InstanceId == instance.Id
                    && x.StepOrder == instance.CurrentStepOrder
                    && x.Status == WorkflowTaskStatus.Pending)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new BusinessException("Không tìm thấy bước đang chờ duyệt.");
            List<WorkflowStepEntity> steps = await _context.WorkflowStepEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.DefinitionId == instance.DefinitionId && x.StepOrder >= instance.CurrentStepOrder)
                .OrderBy(x => x.StepOrder)
                .ToListAsync(cancellationToken);
            WorkflowStepEntity step = steps.FirstOrDefault(x => x.StepOrder == instance.CurrentStepOrder)
                ?? throw new BusinessException("Không tìm thấy bước duyệt hiện tại.");

            if (!await CanActAsync(task, step, cancellationToken))
            {
                throw new BusinessException($"Đơn đang chờ duyệt ở bước \"{step.Name}\", bạn không phải người duyệt bước này.");
            }

            DateTime now = DateTime.UtcNow;
            Guid? actorUserId = _currentUser.UserId;
            task.Status = WorkflowTaskStatus.Done;
            task.Action = approve ? WorkflowTaskAction.Approve : WorkflowTaskAction.Reject;
            task.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            task.ActedAt = now;
            task.ActedByUserId = actorUserId;
            task.UpdatedAt = now;
            task.UpdatedBy = actorUserId;
            instance.UpdatedAt = now;
            instance.UpdatedBy = actorUserId;

            WorkflowStepEntity? next = approve && !step.IsFinal ? steps.FirstOrDefault(x => x.StepOrder > step.StepOrder) : null;
            if (next == null)
            {
                // Chưa lưu: nơi gọi lưu cùng lúc với trạng thái của đơn, đơn lỗi thì bước duyệt cũng không bị ghi
                instance.Status = approve ? WorkflowInstanceStatus.Approved : WorkflowInstanceStatus.Rejected;
                instance.CompletedAt = now;
                return true;
            }

            Guid? subjectEmployeeId = await ResolveSubjectEmployeeIdAsync(instance.EntityType, instance.EntityId, cancellationToken);
            Guid? assigneeId = await ResolveAssigneeAsync(next, subjectEmployeeId, cancellationToken);
            instance.CurrentStepOrder = next.StepOrder;
            _ = _context.WorkflowTaskEntities.Add(new WorkflowTaskEntity
            {
                InstanceId = instance.Id,
                StepOrder = next.StepOrder,
                AssigneeEmployeeId = assigneeId,
                Status = WorkflowTaskStatus.Pending,
                CreatedAt = now,
            });
            _ = await _context.SaveChangesAsync(cancellationToken);
            await NotifyStepAsync(instance, next, assigneeId, cancellationToken);
            return false;
        }

        /// <summary>
        /// Quản trị viên duyệt được mọi bước. HR được duyệt thay bước của quản lý và bước HR. Bước theo vai trò chỉ người giữ vai trò đó.
        /// </summary>
        private async Task<bool> CanActAsync(WorkflowTaskEntity task, WorkflowStepEntity step, CancellationToken cancellationToken)
        {
            if (_currentUser.IsAdmin)
            {
                return true;
            }

            Guid? employeeId = _currentUser.EmployeeId;
            if (employeeId.HasValue && task.AssigneeEmployeeId == employeeId)
            {
                return true;
            }

            List<string> roles = await GetRoleCodesAsync(employeeId, _currentUser.UserId, cancellationToken);
            return MatchesRole(step, roles);
        }

        private static bool MatchesRole(WorkflowStepEntity step, List<string> roles)
        {
            return step.ApproverResolver == WorkflowApproverResolver.Role
                ? !string.IsNullOrWhiteSpace(step.RequiredRoleCode)
                    && roles.Contains(step.RequiredRoleCode.Trim().ToUpperInvariant())
                : roles.Contains(RoleCodes.Hr.ToUpperInvariant());
        }

        private async Task NotifyStepAsync(
            WorkflowInstanceEntity instance, WorkflowStepEntity step, Guid? assigneeId, CancellationToken cancellationToken)
        {
            List<Guid> employeeIds = [];
            if (assigneeId.HasValue)
            {
                employeeIds.Add(assigneeId.Value);
            }
            else
            {
                string role = step.ApproverResolver == WorkflowApproverResolver.Role
                    ? (step.RequiredRoleCode ?? string.Empty).Trim().ToUpperInvariant()
                    : RoleCodes.Hr.ToUpperInvariant();
                employeeIds = await (
                    from ur in _context.UserRoleEntities.AsNoTracking()
                    join r in _context.RoleEntities.AsNoTracking() on ur.RoleId equals r.Id
                    where !ur.IsDeleted && !r.IsDeleted && r.IsActive && ur.EmployeeId != null && r.Code.ToUpper() == role
                    select ur.EmployeeId!.Value).Distinct().ToListAsync(cancellationToken);
            }

            foreach (Guid employeeId in employeeIds)
            {
                _ = await _notifications.CreateNotifyForEmployeeAsync(
                    employeeId, "Có đơn chờ bạn duyệt", $"Đơn đã chuyển tới bước \"{step.Name}\".",
                    NotificationType.System, NotificationSeverity.Info, "/workflow/inbox", "WORKFLOW", instance.Id,
                    _currentUser.UserId, cancellationToken);
            }
        }

        public async Task CancelAsync(string entityType, Guid entityId, CancellationToken cancellationToken = default)
        {
            string type = NormalizeEntityType(entityType);
            List<WorkflowInstanceEntity> instances = await _context.WorkflowInstanceEntities
                .Where(x => !x.IsDeleted && x.EntityType == type && x.EntityId == entityId && x.Status == WorkflowInstanceStatus.Running)
                .ToListAsync(cancellationToken);
            List<Guid> ids = instances.Select(x => x.Id).ToList();
            List<WorkflowTaskEntity> tasks = await _context.WorkflowTaskEntities
                .Where(x => !x.IsDeleted && ids.Contains(x.InstanceId) && x.Status == WorkflowTaskStatus.Pending)
                .ToListAsync(cancellationToken);
            foreach (WorkflowInstanceEntity instance in instances)
            {
                instance.Status = WorkflowInstanceStatus.Cancelled;
                instance.CompletedAt = instance.UpdatedAt = DateTime.UtcNow;
            }

            foreach (WorkflowTaskEntity task in tasks)
            {
                task.Status = WorkflowTaskStatus.Skipped;
                task.UpdatedAt = DateTime.UtcNow;
            }
        }

        public async Task<List<WorkflowInboxItemDto>> GetInboxAsync(
            Guid employeeId,
            CancellationToken cancellationToken = default)
        {
            if (employeeId == Guid.Empty)
            {
                return [];
            }

            Guid? userId = await _context.EmployeeEntities.AsNoTracking()
                .Where(x => x.Id == employeeId).Select(x => x.UserId).FirstOrDefaultAsync(cancellationToken);
            List<string> roleCodes = await GetRoleCodesAsync(employeeId, userId, cancellationToken);

            var pending = await (
                from t in _context.WorkflowTaskEntities.AsNoTracking()
                join i in _context.WorkflowInstanceEntities.AsNoTracking() on t.InstanceId equals i.Id
                join s in _context.WorkflowStepEntities.AsNoTracking()
                    on new { i.DefinitionId, t.StepOrder } equals new { s.DefinitionId, s.StepOrder }
                where !t.IsDeleted && !i.IsDeleted && !s.IsDeleted
                    && t.Status == WorkflowTaskStatus.Pending
                    && i.Status == WorkflowInstanceStatus.Running
                select new { Task = t, Instance = i, Step = s }
            ).ToListAsync(cancellationToken);

            List<WorkflowInboxItemDto> result = [];
            foreach (var row in pending)
            {
                bool match = row.Task.AssigneeEmployeeId == employeeId
                    || (row.Task.AssigneeEmployeeId == null && MatchesRole(row.Step, roleCodes));

                if (!match)
                {
                    continue;
                }

                result.Add(new WorkflowInboxItemDto
                {
                    TaskId = row.Task.Id,
                    InstanceId = row.Instance.Id,
                    EntityType = row.Instance.EntityType,
                    EntityId = row.Instance.EntityId,
                    StepOrder = row.Step.StepOrder,
                    StepName = row.Step.Name,
                    ApproverResolver = row.Step.ApproverResolver,
                    InstanceStatus = row.Instance.Status,
                    StartedAt = row.Instance.StartedAt,
                    AssigneeEmployeeId = row.Task.AssigneeEmployeeId,
                });
            }

            return result.OrderByDescending(x => x.StartedAt).ToList();
        }

        private async Task<WorkflowDefinitionEntity?> ResolveActiveDefinitionAsync(
            string entityType,
            Guid? companyId,
            CancellationToken cancellationToken)
        {
            IQueryable<WorkflowDefinitionEntity> q = _context.WorkflowDefinitionEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.IsActive && x.EntityType == entityType);

            if (companyId.HasValue && companyId != Guid.Empty)
            {
                WorkflowDefinitionEntity? companyDef = await q
                    .Where(x => x.CompanyId == companyId)
                    .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
                    .FirstOrDefaultAsync(cancellationToken);
                if (companyDef != null)
                {
                    return companyDef;
                }
            }

            return await q
                .Where(x => x.CompanyId == null)
                .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);
        }

        private async Task<Guid?> ResolveAssigneeAsync(
            WorkflowStepEntity step,
            Guid? subjectEmployeeId,
            CancellationToken cancellationToken)
        {
            string resolver = (step.ApproverResolver ?? string.Empty).Trim().ToUpperInvariant();
            return resolver == WorkflowApproverResolver.Manager && subjectEmployeeId.HasValue
                ? await LeaveApproverResolver.ResolveAsync(_context, subjectEmployeeId.Value, cancellationToken)
                : null;
        }

        /// <summary>
        /// Đơn không có quy trình thì người duyệt phải có quyền duyệt loại đơn đó và thấy được nhân viên đứng tên đơn.
        /// Không tự duyệt đơn của mình, trừ khi quyền là toàn công ty; đề nghị thanh toán thì chỉ quản trị viên được tự duyệt.
        /// </summary>
        private async Task EnsureCanDecideDirectlyAsync(string type, Guid entityId, bool approve, CancellationToken cancellationToken)
        {
            if (_currentUser.UserId is null || _currentUser.IsAdmin)
            {
                return;
            }

            string permission = type switch
            {
                WorkflowEntityType.Leave => approve ? PermissionCodes.OperateLeaveApprove : PermissionCodes.OperateLeaveReject,
                WorkflowEntityType.Ot => PermissionCodes.OperateOvertimeApprove,
                WorkflowEntityType.Complaint => PermissionCodes.OperateAttendanceComplaintReview,
                WorkflowEntityType.Transfer => PermissionCodes.HrTransferApprove,
                WorkflowEntityType.Discipline => PermissionCodes.DisciplineViolationApprove,
                WorkflowEntityType.RecruitmentRequest => PermissionCodes.RecruitmentRequestApprove,
                WorkflowEntityType.ShiftSwap => PermissionCodes.OperateShiftSwapApprove,
                WorkflowEntityType.Expense => PermissionCodes.PayrollExpenseApprove,
                _ => string.Empty,
            };
            if (!_currentUser.HasPermission(permission))
            {
                throw AppException.Forbidden("Bạn không có quyền duyệt đơn này.");
            }

            if (await _dataScope.GetEffectiveScopeAsync(permission, cancellationToken) == DataScopes.All && type != WorkflowEntityType.Expense)
            {
                return;
            }

            Guid? subject = await ResolveSubjectEmployeeIdAsync(type, entityId, cancellationToken);
            if (subject is null || subject == _currentUser.EmployeeId
                || !await _context.CanViewEmployeeAsync(subject.Value, _dataScope, permission, cancellationToken))
            {
                throw AppException.Forbidden(subject == _currentUser.EmployeeId ? "Bạn không tự duyệt đơn của mình được." : "Đơn này không thuộc phạm vi bạn được duyệt.");
            }
        }

        private async Task<Guid?> ResolveSubjectEmployeeIdAsync(
            string entityType,
            Guid entityId,
            CancellationToken cancellationToken)
        {
            return entityType switch
            {
                WorkflowEntityType.Leave => await _context.RegisterDayOffEntities.AsNoTracking()
                    .Where(x => x.Id == entityId && !x.IsDeleted)
                    .Select(x => (Guid?)x.EmployeeId)
                    .FirstOrDefaultAsync(cancellationToken),
                WorkflowEntityType.Ot => await _context.OvertimeRequestEntities.AsNoTracking()
                    .Where(x => x.Id == entityId && !x.IsDeleted)
                    .Select(x => (Guid?)x.EmployeeId)
                    .FirstOrDefaultAsync(cancellationToken),
                WorkflowEntityType.Complaint => await _context.AttendanceComplaintEntities.AsNoTracking()
                    .Where(x => x.Id == entityId && !x.IsDeleted)
                    .Select(x => (Guid?)x.EmployeeId)
                    .FirstOrDefaultAsync(cancellationToken),
                WorkflowEntityType.ShiftSwap => await _context.ShiftSwapEntities.AsNoTracking()
                    .Where(x => x.Id == entityId && !x.IsDeleted)
                    .Select(x => (Guid?)x.EmployeeId)
                    .FirstOrDefaultAsync(cancellationToken),
                WorkflowEntityType.Expense => await _context.ExpenseClaimEntities.AsNoTracking()
                    .Where(x => x.Id == entityId && !x.IsDeleted)
                    .Select(x => (Guid?)x.EmployeeId)
                    .FirstOrDefaultAsync(cancellationToken),
                WorkflowEntityType.Discipline => await _context.ViolationEntities.AsNoTracking()
                    .Where(x => x.Id == entityId && !x.IsDeleted)
                    .Select(x => (Guid?)x.EmployeeId)
                    .FirstOrDefaultAsync(cancellationToken),
                WorkflowEntityType.Transfer => await _context.TransferEmployeeEntities.AsNoTracking()
                    .Where(x => x.Id == entityId && !x.IsDeleted)
                    .Select(x => (Guid?)x.EmployeeId)
                    .FirstOrDefaultAsync(cancellationToken),
                WorkflowEntityType.RecruitmentRequest => await _context.RecruitmentRequestEntities.AsNoTracking()
                    .Where(x => x.Id == entityId && !x.IsDeleted)
                    .Select(x => x.RequestedByEmployeeId)
                    .FirstOrDefaultAsync(cancellationToken),
                _ => null,
            };
        }

        private async Task<List<string>> GetRoleCodesAsync(
            Guid? employeeId,
            Guid? userId,
            CancellationToken cancellationToken)
        {
            return await (
                from ur in _context.UserRoleEntities.AsNoTracking()
                join r in _context.RoleEntities.AsNoTracking() on ur.RoleId equals r.Id
                where !ur.IsDeleted && !r.IsDeleted && r.IsActive
                    && ((employeeId != null && ur.EmployeeId == employeeId) || (userId != null && ur.UserId == userId))
                select r.Code.ToUpper()
            ).Distinct().ToListAsync(cancellationToken);
        }

        internal static string NormalizeEntityType(string? entityType)
        {
            string t = (entityType ?? string.Empty).Trim().ToUpperInvariant();
            return t is WorkflowEntityType.Leave
                or WorkflowEntityType.Ot
                or WorkflowEntityType.Transfer
                or WorkflowEntityType.Discipline
                or WorkflowEntityType.RecruitmentRequest
                or WorkflowEntityType.Complaint
                or WorkflowEntityType.ShiftSwap
                or WorkflowEntityType.Expense
                ? t
                : string.Empty;
        }
    }
}
