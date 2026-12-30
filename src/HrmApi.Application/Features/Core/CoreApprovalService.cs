using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Services;
using HrmApi.Application.Features.RegisterDayOffs.Commands;
using HrmApi.Application.Features.Workflow;
using HrmApi.Domain.Entities.Core;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Core;

public sealed record CoreField(string Label, string Value);

public sealed record CoreApproval(
    string Id, string Type, string TypeName, string Code, string Title, string? Summary, decimal? Amount, string? RequesterName, DateTime SubmittedAt,
    DateTime? DueAt, string Status, string Url, IReadOnlyList<CoreField> Fields, bool CanApprove, bool CanReject);

public sealed record CoreApprovalList(int Total, IReadOnlyList<CoreApproval> Items);

public sealed class CoreDecideRequest
{
    public string? Action { get; set; }
    public string? Comment { get; set; }
    public string? IdempotencyKey { get; set; }
}

/// <summary>Đơn đã có người xử lý trước.</summary>
public sealed class AlreadyDecidedException() : Exception("Đơn này đã được xử lý hoặc không còn chờ duyệt.");

/// <summary>
/// Hộp duyệt chung của Core: gồm đơn đang ở bước duyệt của người dùng theo quy trình, và đơn không có quy trình mà người đó có quyền duyệt.
/// </summary>
public sealed class CoreApprovalService(
    IApplicationDbContext db, ICurrentUserService currentUser, IWorkflowEngine workflow, IDataScopeService dataScope, ISender sender)
{
    private const int MaxDone = 200;

    private static readonly Dictionary<string, (string Name, string Permission, string Url)> Types = new()
    {
        [WorkflowEntityType.Leave] = ("Đơn nghỉ phép", PermissionCodes.OperateLeaveApprove, "/operate-manager/time-attendance/leave/detail/"),
        [WorkflowEntityType.Ot] = ("Đơn tăng ca", PermissionCodes.OperateOvertimeApprove, "/operate-manager/time-attendance/overtime-request"),
        [WorkflowEntityType.Complaint] = ("Khiếu nại chấm công", PermissionCodes.OperateAttendanceComplaintReview, "/operate-manager/time-attendance/attendance-complaint"),
        [WorkflowEntityType.ShiftSwap] = ("Đơn đổi ca", PermissionCodes.OperateShiftSwapApprove, "/operate-manager/shift/shift-swap"),
        [WorkflowEntityType.Expense] = ("Đề nghị thanh toán", PermissionCodes.PayrollExpenseApprove, "/payroll/expense"),
        [WorkflowEntityType.Transfer] = ("Đơn điều chuyển", PermissionCodes.HrTransferApprove, "/human-resource/transfer/detail/"),
        [WorkflowEntityType.Discipline] = ("Biên bản vi phạm", PermissionCodes.DisciplineViolationApprove, "/discipline/violation/detail/"),
        [WorkflowEntityType.RecruitmentRequest] = ("Yêu cầu tuyển dụng", PermissionCodes.RecruitmentRequestApprove, "/recruitment/request/detail/"),
    };

    private sealed class Row
    {
        public string Type { get; set; } = string.Empty;
        public Guid Id { get; set; }
        public Guid? EmployeeId { get; set; }
        public DateTime At { get; set; }
        public string Status { get; set; } = "PENDING";
    }

    public async Task<CoreApprovalList> GetAsync(string? view, int page, int pageSize, CancellationToken ct)
    {
        bool done = view == "DONE";
        List<Row> rows = done ? await DoneAsync(ct) : await PendingAsync(ct);
        (page, pageSize) = (Math.Max(page, 1), Math.Clamp(pageSize, 1, 200));
        List<Row> shown = [.. rows.OrderByDescending(r => r.At).Skip((page - 1) * pageSize).Take(pageSize)];
        Dictionary<(string, Guid), CoreApproval> details = [];
        foreach (IGrouping<string, Row> group in shown.GroupBy(r => r.Type))
        {
            foreach (CoreApproval item in await DescribeAsync(group.Key, [.. group.Select(r => r.Id)], ct))
            {
                details[(group.Key, Guid.Parse(item.Id))] = item;
            }
        }

        return new CoreApprovalList(rows.Count, [.. shown.Where(r => details.ContainsKey((r.Type, r.Id)))
            .Select(r => details[(r.Type, r.Id)] with { Id = $"{r.Type}:{r.Id}", Status = r.Status, CanApprove = !done, CanReject = !done })]);
    }

    public async Task DecideAsync(string id, CoreDecideRequest request, CancellationToken ct)
    {
        bool approve = request.Action switch
        {
            "APPROVE" => true,
            "REJECT" => false,
            _ => throw AppException.BadRequest("Hành động không hợp lệ."),
        };
        if (!approve && string.IsNullOrWhiteSpace(request.Comment))
        {
            throw AppException.BadRequest("Vui lòng nhập lý do từ chối.");
        }

        if (id.Split(':') is not [var type, var text] || !Types.ContainsKey(type) || !Guid.TryParse(text, out Guid entityId))
        {
            throw AppException.NotFound("Không tìm thấy đơn cần duyệt.");
        }

        Guid me = currentUser.UserId!.Value;
        string? key = request.IdempotencyKey?.Trim() is { Length: > 0 } given ? given.Length <= 200 ? given : throw AppException.BadRequest("Mã chống trùng quá dài.") : null;
        if (key != null && await db.CoreDecisionEntities.AnyAsync(d => d.UserId == me && d.Key == key, ct))
        {
            return;
        }

        if (!(await PendingAsync(ct)).Any(r => r.Type == type && r.Id == entityId))
        {
            throw await Waiting(type).AnyAsync(r => r.Id == entityId, ct)
                ? AppException.Forbidden("Đơn đang chờ người khác duyệt.")
                : new AlreadyDecidedException();
        }

        try
        {
            if (!await sender.Send(WorkflowDecisions.Create(type, entityId, approve, request.Comment), ct))
            {
                throw new AlreadyDecidedException();
            }
        }
        catch (BusinessException)
        {
            db.ClearTracked();
            if (!await Waiting(type).AnyAsync(r => r.Id == entityId, ct))
            {
                throw new AlreadyDecidedException();
            }

            throw;
        }

        if (key != null)
        {
            _ = db.CoreDecisionEntities.Add(new CoreDecisionEntity { UserId = me, Key = key });
            _ = await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>Mọi đơn chưa xong của một loại, chưa xét người duyệt.</summary>
    private IQueryable<Row> Waiting(string type) => type switch
    {
        WorkflowEntityType.Leave => db.RegisterDayOffEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Status == DayOffStatus.PENDING)
            .Select(x => new Row { Id = x.Id, EmployeeId = x.EmployeeId, At = x.CreatedAt }),
        WorkflowEntityType.Ot => db.OvertimeRequestEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Status == OvertimeRequestStatus.Submitted)
            .Select(x => new Row { Id = x.Id, EmployeeId = x.EmployeeId, At = x.CreatedAt }),
        WorkflowEntityType.Complaint => db.AttendanceComplaintEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Status == AttendanceComplaintStatus.PENDING)
            .Select(x => new Row { Id = x.Id, EmployeeId = x.EmployeeId, At = x.CreatedAt }),
        WorkflowEntityType.ShiftSwap => db.ShiftSwapEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Status == ShiftSwapStatus.Submitted)
            .Select(x => new Row { Id = x.Id, EmployeeId = x.EmployeeId, At = x.CreatedAt }),
        WorkflowEntityType.Expense => db.ExpenseClaimEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Status == ExpenseClaimStatus.Submitted)
            .Select(x => new Row { Id = x.Id, EmployeeId = x.EmployeeId, At = x.CreatedAt }),
        WorkflowEntityType.Transfer => db.TransferEmployeeEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Status == TransferStatus.Pending)
            .Select(x => new Row { Id = x.Id, EmployeeId = x.EmployeeId, At = x.CreatedAt }),
        WorkflowEntityType.Discipline => db.ViolationEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Status == ViolationStatus.Pending)
            .Select(x => new Row { Id = x.Id, EmployeeId = x.EmployeeId, At = x.CreatedAt }),
        _ => db.RecruitmentRequestEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Status == RecruitmentRequestStatus.Pending)
            .Select(x => new Row { Id = x.Id, EmployeeId = x.RequestedByEmployeeId, At = x.CreatedAt }),
    };

    private async Task<List<Row>> PendingAsync(CancellationToken ct)
    {
        List<Row> result = [];
        Guid? me = currentUser.EmployeeId;
        if (me.HasValue && currentUser.HasPermission(PermissionCodes.WorkflowInbox))
        {
            result.AddRange((await workflow.GetInboxAsync(me.Value, ct)).Where(i => Types.ContainsKey(i.EntityType))
                .Select(i => new Row { Type = i.EntityType, Id = i.EntityId, At = DateTime.SpecifyKind(i.StartedAt, DateTimeKind.Utc) }));
        }

        foreach ((string type, (string _, string permission, string _)) in Types)
        {
            if (!currentUser.HasPermission(permission))
            {
                continue;
            }

            IQueryable<Row> rows = Waiting(type).Where(r => (me == null || r.EmployeeId != me)
                && !db.WorkflowInstanceEntities.Any(i => !i.IsDeleted && i.EntityType == type && i.EntityId == r.Id && i.Status == WorkflowInstanceStatus.Running));
            if (await dataScope.GetEffectiveScopeAsync(permission, ct) != DataScopes.All)
            {
                IQueryable<Guid> visible = (await db.EmployeeEntities.AsNoTracking().ApplyOwnerDataScopeAsync(x => x.Id, db, dataScope, permission, ct)).Select(x => x.Id);
                rows = rows.Where(r => r.EmployeeId != null && visible.Contains(r.EmployeeId.Value));
            }

            foreach (Row row in await rows.ToListAsync(ct))
            {
                row.Type = type;
                result.Add(row);
            }
        }

        return [.. result.DistinctBy(r => (r.Type, r.Id))];
    }

    private async Task<List<Row>> DoneAsync(CancellationToken ct)
    {
        Guid? me = currentUser.EmployeeId;
        Guid? user = currentUser.UserId;
        List<Row> result = await (
            from t in db.WorkflowTaskEntities.AsNoTracking()
            join i in db.WorkflowInstanceEntities.AsNoTracking() on t.InstanceId equals i.Id
            where !t.IsDeleted && t.Status == WorkflowTaskStatus.Done && t.ActedByUserId == user && t.ActedAt != null
            orderby t.ActedAt descending
            select new Row { Type = i.EntityType, Id = i.EntityId, At = t.ActedAt!.Value, Status = t.Action == WorkflowTaskAction.Approve ? "APPROVED" : "REJECTED" })
            .Take(MaxDone).ToListAsync(ct);
        if (me.HasValue)
        {
            result.AddRange(await db.RegisterDayOffEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.ApproverId == me && x.ApprovedAt != null && (x.Status == DayOffStatus.APPROVED || x.Status == DayOffStatus.REJECTED))
                .OrderByDescending(x => x.ApprovedAt).Take(MaxDone)
                .Select(x => new Row { Type = WorkflowEntityType.Leave, Id = x.Id, At = x.ApprovedAt!.Value, Status = x.Status == DayOffStatus.APPROVED ? "APPROVED" : "REJECTED" }).ToListAsync(ct));
            result.AddRange(await db.OvertimeRequestEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.ApproverId == me && x.ReviewedAt != null && (x.Status == OvertimeRequestStatus.Approved || x.Status == OvertimeRequestStatus.Rejected))
                .OrderByDescending(x => x.ReviewedAt).Take(MaxDone)
                .Select(x => new Row { Type = WorkflowEntityType.Ot, Id = x.Id, At = x.ReviewedAt!.Value, Status = x.Status }).ToListAsync(ct));
            result.AddRange(await db.AttendanceComplaintEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.ApproverId == me && x.ReviewedAt != null && (x.Status == AttendanceComplaintStatus.APPROVED || x.Status == AttendanceComplaintStatus.REJECTED))
                .OrderByDescending(x => x.ReviewedAt).Take(MaxDone)
                .Select(x => new Row { Type = WorkflowEntityType.Complaint, Id = x.Id, At = x.ReviewedAt!.Value, Status = x.Status == AttendanceComplaintStatus.APPROVED ? "APPROVED" : "REJECTED" }).ToListAsync(ct));
            result.AddRange(await db.ShiftSwapEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.ApproverId == me && x.ReviewedAt != null && (x.Status == ShiftSwapStatus.Approved || x.Status == ShiftSwapStatus.Rejected))
                .OrderByDescending(x => x.ReviewedAt).Take(MaxDone)
                .Select(x => new Row { Type = WorkflowEntityType.ShiftSwap, Id = x.Id, At = x.ReviewedAt!.Value, Status = x.Status }).ToListAsync(ct));
            result.AddRange(await db.ExpenseClaimEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.ApproverId == me && x.ReviewedAt != null && x.Status != ExpenseClaimStatus.Submitted)
                .OrderByDescending(x => x.ReviewedAt).Take(MaxDone)
                .Select(x => new Row { Type = WorkflowEntityType.Expense, Id = x.Id, At = x.ReviewedAt!.Value, Status = x.Status == ExpenseClaimStatus.Rejected ? "REJECTED" : "APPROVED" }).ToListAsync(ct));
            result.AddRange(await db.RecruitmentRequestEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.ApprovedByEmployeeId == me && x.ApprovedAt != null)
                .OrderByDescending(x => x.ApprovedAt).Take(MaxDone)
                .Select(x => new Row { Type = WorkflowEntityType.RecruitmentRequest, Id = x.Id, At = x.ApprovedAt!.Value, Status = x.Status == RecruitmentRequestStatus.Rejected ? "REJECTED" : "APPROVED" }).ToListAsync(ct));
        }

        return [.. result.Where(r => Types.ContainsKey(r.Type)).DistinctBy(r => (r.Type, r.Id)).OrderByDescending(r => r.At).Take(MaxDone)];
    }

    private async Task<List<CoreApproval>> DescribeAsync(string type, List<Guid> ids, CancellationToken ct)
    {
        (string typeName, _, string url) = Types[type];
        CoreApproval Build(Guid id, string? code, string title, string? summary, string? requester, DateTime at, params (string Label, string? Value)[] fields) => new(
            id.ToString(), type, typeName, code ?? string.Empty, title, summary, null, requester, DateTime.SpecifyKind(at, DateTimeKind.Utc), null, "PENDING",
            url.EndsWith('/') ? url + id : url, [.. fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)).Select(f => new CoreField(f.Label, f.Value!))], true, true);
        static string Name(string? full, string last, string first) => string.IsNullOrWhiteSpace(full) ? $"{last} {first}".Trim() : full;
        static string Minutes(int value) => value % 60 == 0 ? $"{value / 60} giờ" : value > 60 ? $"{value / 60} giờ {value % 60} phút" : $"{value} phút";

        switch (type)
        {
            case WorkflowEntityType.Leave:
                return [.. (await db.RegisterDayOffEntities.AsNoTracking().Include(x => x.Employee!.Department).Include(x => x.DayOffConfig).Where(x => ids.Contains(x.Id)).ToListAsync(ct))
                    .Select(x =>
                    {
                        string who = Name(x.Employee!.FullName, x.Employee.LastName, x.Employee.FirstName);
                        return Build(x.Id, null, $"{who} xin nghỉ {LeaveText.Describe(x)}", x.Reason, who, x.CreatedAt,
                            ("Loại nghỉ", x.DayOffConfig?.Name), ("Thời gian", LeaveText.Describe(x)), ("Phòng ban", x.Employee.Department?.Name), ("Lý do", x.Reason));
                    })];
            case WorkflowEntityType.Ot:
                return [.. (await db.OvertimeRequestEntities.AsNoTracking().Include(x => x.Employee!.Department).Where(x => ids.Contains(x.Id)).ToListAsync(ct))
                    .Select(x =>
                    {
                        string who = Name(x.Employee!.FullName, x.Employee.LastName, x.Employee.FirstName);
                        return Build(x.Id, x.Code, $"{who} xin tăng ca {Minutes(x.RequestedMinutes)} ngày {x.WorkDate:dd/MM/yyyy}", x.Reason, who, x.CreatedAt,
                            ("Ngày", x.WorkDate.ToString("dd/MM/yyyy")), ("Giờ", $"{x.FromTime:hh\\:mm} đến {x.ToTime:hh\\:mm}"), ("Phòng ban", x.Employee.Department?.Name), ("Lý do", x.Reason));
                    })];
            case WorkflowEntityType.Complaint:
                return [.. (await db.AttendanceComplaintEntities.AsNoTracking().Include(x => x.Employee!.Department).Where(x => ids.Contains(x.Id)).ToListAsync(ct))
                    .Select(x =>
                    {
                        string who = Name(x.Employee!.FullName, x.Employee.LastName, x.Employee.FirstName);
                        return Build(x.Id, null, $"{who} khiếu nại công ngày {x.WorkDate:dd/MM/yyyy}", x.Reason, who, x.CreatedAt,
                            ("Ngày", x.WorkDate.ToString("dd/MM/yyyy")), ("Giờ vào đề nghị", x.RequestedCheckInTime?.ToString("hh\\:mm")),
                            ("Giờ ra đề nghị", x.RequestedCheckOutTime?.ToString("hh\\:mm")), ("Phòng ban", x.Employee.Department?.Name), ("Lý do", x.Reason));
                    })];
            case WorkflowEntityType.ShiftSwap:
                return [.. (await db.ShiftSwapEntities.AsNoTracking().Include(x => x.Employee!.Department).Include(x => x.PeerEmployee).Where(x => ids.Contains(x.Id)).ToListAsync(ct))
                    .Select(x =>
                    {
                        string who = Name(x.Employee!.FullName, x.Employee.LastName, x.Employee.FirstName), peer = Name(x.PeerEmployee!.FullName, x.PeerEmployee.LastName, x.PeerEmployee.FirstName);
                        return Build(x.Id, x.Code, x.PeerWorkDate is null ? $"{who} nhờ {peer} làm thay ngày {x.WorkDate:dd/MM/yyyy}" : $"{who} đổi ca với {peer}", x.Reason, who, x.CreatedAt,
                            ("Ca của người xin đổi", x.WorkDate.ToString("dd/MM/yyyy")), ("Ca nhận lại", x.PeerWorkDate?.ToString("dd/MM/yyyy")), ("Phòng ban", x.Employee.Department?.Name), ("Lý do", x.Reason));
                    })];
            case WorkflowEntityType.Expense:
                return [.. (await db.ExpenseClaimEntities.AsNoTracking().Include(x => x.Employee!.Department).Where(x => ids.Contains(x.Id)).ToListAsync(ct))
                    .Select(x =>
                    {
                        string who = Name(x.Employee!.FullName, x.Employee.LastName, x.Employee.FirstName);
                        return Build(x.Id, x.Code, $"{who} đề nghị thanh toán {x.TotalAmount.ToString("#,0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))} đ", x.Title, who, x.CreatedAt,
                            ("Nội dung", x.Title), ("Nơi đến", x.Destination), ("Thời gian", x.IsTrip ? $"{x.FromDate:dd/MM/yyyy} đến {x.ToDate:dd/MM/yyyy}" : null), ("Phòng ban", x.Employee.Department?.Name));
                    })];
            case WorkflowEntityType.Transfer:
                return [.. (await db.TransferEmployeeEntities.AsNoTracking().Include(x => x.Employee!.Department)
                    .Include(x => x.TransferDetails).ThenInclude(d => d.NewDepartment)
                    .Include(x => x.TransferDetails).ThenInclude(d => d.NewPosition!.PositionMaster).Where(x => ids.Contains(x.Id)).ToListAsync(ct))
                    .Select(x =>
                    {
                        string who = Name(x.Employee!.FullName, x.Employee.LastName, x.Employee.FirstName);
                        return Build(x.Id, x.Code, $"Điều chuyển {who} từ {x.EffectiveDate:dd/MM/yyyy}", x.Reason, who, x.CreatedAt,
                            ("Phòng ban hiện tại", x.Employee.Department?.Name), ("Phòng ban mới", x.TransferDetails.Select(d => d.NewDepartment?.Name).FirstOrDefault(n => n != null)),
                            ("Vị trí mới", x.TransferDetails.Select(d => d.NewPosition?.PositionMaster?.Name).FirstOrDefault(n => n != null)), ("Lý do", x.Reason));
                    })];
            case WorkflowEntityType.Discipline:
                return [.. (await db.ViolationEntities.AsNoTracking().Include(x => x.Employee!.Department).Include(x => x.ViolationType).Where(x => ids.Contains(x.Id)).ToListAsync(ct))
                    .Select(x =>
                    {
                        string who = Name(x.Employee!.FullName, x.Employee.LastName, x.Employee.FirstName);
                        return Build(x.Id, x.Code, $"Biên bản vi phạm {x.Code} của {who}", x.Description, who, x.CreatedAt,
                            ("Loại vi phạm", x.ViolationType?.Name), ("Ngày xảy ra", x.OccurredAt.ToString("dd/MM/yyyy")), ("Phòng ban", x.Employee.Department?.Name), ("Quyết định", x.Decision));
                    })];
            default:
                return [.. (await db.RecruitmentRequestEntities.AsNoTracking().Include(x => x.Department).Include(x => x.RequestedByEmployee).Where(x => ids.Contains(x.Id)).ToListAsync(ct))
                    .Select(x =>
                    {
                        string? who = x.RequestedByEmployee is { } e ? Name(e.FullName, e.LastName, e.FirstName) : null;
                        return Build(x.Id, x.Code, $"Tuyển {x.Quantity} người: {x.Title}", x.Reason, who, x.CreatedAt,
                            ("Số lượng", x.Quantity.ToString()), ("Phòng ban", x.Department?.Name), ("Cần từ ngày", x.ExpectedStartDate?.ToString("dd/MM/yyyy")), ("Lý do", x.Reason));
                    })];
        }
    }
}
