using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.DTOs.Workflow;
using HrmApi.Application.Features.AttendanceComplaints;
using HrmApi.Application.Features.Discipline;
using HrmApi.Application.Features.OvertimeRequests;
using HrmApi.Application.Features.Recruitment;
using HrmApi.Application.Features.RegisterDayOffs.Commands;
using HrmApi.Application.Features.TransferEmployees.Commands;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Workflow
{
    public class GetWorkflowInboxQuery : IRequest<List<WorkflowInboxItemDto>>
    {
        public Guid? EmployeeId { get; set; }
    }

    public class GetWorkflowInboxQueryHandler : IRequestHandler<GetWorkflowInboxQuery, List<WorkflowInboxItemDto>>
    {
        private readonly IWorkflowEngine _engine;
        private readonly ICurrentUserService _currentUser;
        public GetWorkflowInboxQueryHandler(IWorkflowEngine engine, ICurrentUserService currentUser)
        {
            _engine = engine;
            _currentUser = currentUser;
        }

        public async Task<List<WorkflowInboxItemDto>> Handle(
            GetWorkflowInboxQuery request, CancellationToken cancellationToken)
        {
            // Chỉ quản trị viên xem được hộp duyệt của người khác
            Guid employeeId = request.EmployeeId is { } eid && eid != Guid.Empty && (_currentUser.IsAdmin || eid == _currentUser.EmployeeId)
                ? eid
                : _currentUser.EmployeeId
                  ?? throw new BusinessException("Tài khoản chưa gắn nhân viên.");
            return await _engine.GetInboxAsync(employeeId, cancellationToken);
        }
    }

    public class GetWorkflowDashboardSummaryQuery : IRequest<WorkflowDashboardSummaryDto> { }

    public class GetWorkflowDashboardSummaryQueryHandler
        : IRequestHandler<GetWorkflowDashboardSummaryQuery, WorkflowDashboardSummaryDto>
    {
        private readonly IApplicationDbContext _context;
        public GetWorkflowDashboardSummaryQueryHandler(IApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<WorkflowDashboardSummaryDto> Handle(
            GetWorkflowDashboardSummaryQuery request, CancellationToken cancellationToken)
        {
            List<WorkflowStatusCountDto> byStatus = await _context.WorkflowInstanceEntities.AsNoTracking()
                .Where(x => !x.IsDeleted)
                .GroupBy(x => x.Status)
                .Select(g => new WorkflowStatusCountDto { Status = g.Key, Count = g.Count() })
                .ToListAsync(cancellationToken);

            List<WorkflowEntityTypeCountDto> byEntityType = await _context.WorkflowInstanceEntities.AsNoTracking()
                .Where(x => !x.IsDeleted)
                .GroupBy(x => x.EntityType)
                .Select(g => new WorkflowEntityTypeCountDto { EntityType = g.Key, Count = g.Count() })
                .ToListAsync(cancellationToken);

            int pendingTasks = await _context.WorkflowTaskEntities.AsNoTracking()
                .CountAsync(x => !x.IsDeleted && x.Status == WorkflowTaskStatus.Pending, cancellationToken);

            return new WorkflowDashboardSummaryDto
            {
                ByStatus = byStatus.OrderBy(x => x.Status).ToList(),
                ByEntityType = byEntityType.OrderBy(x => x.EntityType).ToList(),
                PendingTaskCount = pendingTasks,
            };
        }
    }

    public class AdvanceWorkflowTaskCommand : AdvanceWorkflowTaskRequest, IRequest<bool> { }

    public class RejectWorkflowTaskCommand : RejectWorkflowTaskRequest, IRequest<bool> { }

    /// <summary>
    /// Duyệt từ hộp thư gọi đúng nghiệp vụ duyệt của từng loại đơn. Việc kiểm tra người duyệt nằm ở IWorkflowEngine.DecideAsync.
    /// </summary>
    public class DecideWorkflowTaskCommandHandler :
        IRequestHandler<AdvanceWorkflowTaskCommand, bool>,
        IRequestHandler<RejectWorkflowTaskCommand, bool>
    {
        private readonly IApplicationDbContext _context;
        private readonly ISender _sender;

        public DecideWorkflowTaskCommandHandler(IApplicationDbContext context, ISender sender)
        {
            _context = context;
            _sender = sender;
        }

        public Task<bool> Handle(AdvanceWorkflowTaskCommand request, CancellationToken cancellationToken)
        {
            return DecideAsync(request.TaskId, true, request.Note, cancellationToken);
        }

        public Task<bool> Handle(RejectWorkflowTaskCommand request, CancellationToken cancellationToken)
        {
            return string.IsNullOrWhiteSpace(request.Note)
                ? throw new BusinessException("Vui lòng nhập lý do từ chối.")
                : DecideAsync(request.TaskId, false, request.Note, cancellationToken);
        }

        private async Task<bool> DecideAsync(Guid taskId, bool approve, string? note, CancellationToken cancellationToken)
        {
            var task = await (
                from t in _context.WorkflowTaskEntities.AsNoTracking()
                join i in _context.WorkflowInstanceEntities.AsNoTracking() on t.InstanceId equals i.Id
                where t.Id == taskId && !t.IsDeleted && !i.IsDeleted
                select new { t.Status, InstanceStatus = i.Status, i.EntityType, i.EntityId })
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new BusinessException("Không tìm thấy việc cần duyệt.");
            if (task.Status != WorkflowTaskStatus.Pending || task.InstanceStatus != WorkflowInstanceStatus.Running)
            {
                throw new BusinessException("Việc này đã được xử lý.");
            }

            return await _sender.Send(WorkflowDecisions.Create(task.EntityType, task.EntityId, approve, note), cancellationToken)
                ? true
                : throw new BusinessException("Không tìm thấy đơn cần duyệt.");
        }
    }

    public static class WorkflowDecisions
    {
        /// <summary>Lệnh duyệt hoặc từ chối đúng nghiệp vụ của từng loại đơn.</summary>
        public static IRequest<bool> Create(string entityType, Guid id, bool approve, string? note)
        {
            return entityType switch
            {
                WorkflowEntityType.Leave when approve => new ApproveRegisterDayOffCommand { Id = id, ApproverNote = note },
                WorkflowEntityType.Leave => new RejectRegisterDayOffCommand { Id = id, ApproverNote = note },
                WorkflowEntityType.Ot => new ReviewOvertimeRequestCommand { Id = id, Approve = approve, ApproverNote = note },
                WorkflowEntityType.Complaint => new ReviewAttendanceComplaintCommand { Id = id, Approve = approve, ApproverNote = note },
                WorkflowEntityType.ShiftSwap => new ShiftPlans.ReviewShiftSwapCommand { Id = id, Approve = approve, Note = note },
                WorkflowEntityType.Expense => new Expenses.ReviewExpenseCommand { Id = id, Approve = approve, Note = note },
                WorkflowEntityType.Transfer when approve => new ApproveTransferEmployeeCommand { Id = id, Note = note },
                WorkflowEntityType.Transfer => new RejectTransferEmployeeCommand { Id = id, Note = note },
                WorkflowEntityType.Discipline => new ReviewViolationCommand { Id = id, Approve = approve, Note = note },
                WorkflowEntityType.RecruitmentRequest when approve => new ApproveRecruitmentRequestCommand { Id = id, ApprovalNote = note },
                WorkflowEntityType.RecruitmentRequest => new RejectRecruitmentRequestCommand { Id = id, ApprovalNote = note },
                _ => throw new BusinessException("Loại đơn không được hỗ trợ."),
            };
        }
    }
}
