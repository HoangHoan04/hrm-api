using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.Common.Services;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.ShiftPlans;

public sealed class CreateShiftSwapRequest
{
    public DateOnly WorkDate { get; set; }
    public Guid PeerEmployeeId { get; set; }

    /// <summary>Trống là nhờ làm thay; trùng <see cref="WorkDate"/> là đổi ca trong cùng ngày.</summary>
    public DateOnly? PeerWorkDate { get; set; }
    public string? Reason { get; set; }
}

public sealed class ShiftSwapPageQuery : PagedRequest
{
    public string? Status { get; set; }
}

public sealed class SwapPeersRequest
{
    public DateOnly WorkDate { get; set; }
}

public sealed class RespondShiftSwapRequest
{
    public Guid Id { get; set; }
    public bool Accept { get; set; }
}

/// <param name="ShiftText">Ca của đồng nghiệp trong ngày hỏi; trống là người đó nghỉ.</param>
public sealed record SwapPeerDto(Guid EmployeeId, string Code, string? Name, string? ShiftText);

public sealed record ShiftSwapDto(
    Guid Id, string Code, Guid EmployeeId, string EmployeeCode, string? EmployeeName, DateOnly WorkDate, string? ShiftText,
    Guid PeerEmployeeId, string PeerCode, string? PeerName, DateOnly? PeerWorkDate, string? PeerShiftText,
    string Reason, string Status, string? ReviewNote, DateTime? CreatedAt, bool WaitingForMe, bool IsMine);

public class ReviewShiftSwapCommand : IRequest<bool>
{
    public Guid Id { get; set; }
    public bool Approve { get; set; }
    public string? Note { get; set; }
}

public class ReviewShiftSwapCommandHandler(ShiftSwapService service) : IRequestHandler<ReviewShiftSwapCommand, bool>
{
    public Task<bool> Handle(ReviewShiftSwapCommand request, CancellationToken cancellationToken) => service.ReviewAsync(request, cancellationToken);
}

/// <summary>Đổi ca: đồng nghiệp đồng ý, rồi quản lý duyệt. Duyệt xong lịch của hai người tự đổi.</summary>
public sealed class ShiftSwapService(IApplicationDbContext db, ICurrentUserService currentUser, IDataScopeService dataScope, IWorkflowEngine workflow, IAttendanceRuleService rules, INotificationService notifications)
{
    private const string Url = "/operate-manager/shift/shift-swap", Target = "SHIFT_SWAP";
    private static readonly string[] Open = [ShiftSwapStatus.WaitingPeer, ShiftSwapStatus.Submitted];

    /// <summary>Đồng nghiệp cùng phòng ban, hoặc cùng chi nhánh khi chưa có phòng ban, kèm ca của họ trong ngày.</summary>
    public async Task<List<SwapPeerDto>> PeersAsync(DateOnly day, CancellationToken ct)
    {
        EmployeeEntity me = await PersonAsync(Me(), ct);
        List<EmployeeEntity> people = await db.EmployeeEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && x.Id != me.Id && x.CompanyId == me.CompanyId && (me.DepartmentId != null ? x.DepartmentId == me.DepartmentId : me.BranchId != null && x.BranchId == me.BranchId)
                && (x.ResignationDate == null || x.ResignationDate > DateTime.UtcNow)).OrderBy(x => x.Code).Take(200).ToListAsync(ct);
        ShiftCalendar calendar = await ShiftCalendar.LoadAsync(db, [.. people.Select(x => x.Id)], day, day, ct);
        return [.. people.Select(x => new SwapPeerDto(x.Id, x.Code, x.FullName, Text(calendar.Get(x.Id, day))))];
    }

    public async Task<Guid> CreateAsync(CreateShiftSwapRequest request, CancellationToken ct)
    {
        Guid me = Me();
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new BusinessException("Vui lòng nhập lý do đổi ca.");
        }

        EmployeeEntity self = await PersonAsync(me, ct), peer = await PersonAsync(request.PeerEmployeeId, ct);
        if (peer.Id == me || peer.CompanyId != self.CompanyId)
        {
            throw new BusinessException("Vui lòng chọn một đồng nghiệp trong công ty.");
        }

        ShiftSwapEntity entity = new()
        {
            Code = $"DC-{BusinessDateHelper.Today():yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            EmployeeId = me,
            WorkDate = request.WorkDate,
            PeerEmployeeId = peer.Id,
            PeerWorkDate = request.PeerWorkDate,
            Reason = request.Reason.Trim(),
            CreatedBy = currentUser.UserId ?? Guid.Empty,
        };
        List<DateOnly> days = [request.WorkDate, request.PeerWorkDate ?? request.WorkDate];
        if (await db.ShiftSwapEntities.AnyAsync(x => !x.IsDeleted && Open.Contains(x.Status) && x.EmployeeId == me && days.Contains(x.WorkDate), ct))
        {
            throw new BusinessException("Bạn đang có đơn đổi ca chưa xong cho ngày này.");
        }

        await PlanAsync(entity, ct);
        db.ShiftSwapEntities.Add(entity);
        await db.SaveChangesAsync(ct);
        await NotifyAsync(peer.Id, "Có đồng nghiệp muốn đổi ca", $"{self.FullName ?? self.Code} {(entity.PeerWorkDate is null ? "nhờ bạn làm thay" : "muốn đổi ca với bạn")} ngày {entity.WorkDate:dd/MM/yyyy}. Lý do: {entity.Reason}", NotificationSeverity.Info, entity.Id, ct);
        return entity.Id;
    }

    public async Task RespondAsync(RespondShiftSwapRequest request, CancellationToken ct)
    {
        Guid me = Me();
        ShiftSwapEntity entity = await db.ShiftSwapEntities.FirstOrDefaultAsync(x => x.Id == request.Id && x.PeerEmployeeId == me && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy đơn đổi ca.");
        if (entity.Status != ShiftSwapStatus.WaitingPeer)
        {
            throw new BusinessException("Đơn này đã được trả lời.");
        }

        if (request.Accept)
        {
            await PlanAsync(entity, ct);
        }

        (entity.Status, entity.UpdatedAt, entity.UpdatedBy) = (request.Accept ? ShiftSwapStatus.Submitted : ShiftSwapStatus.Rejected, DateTime.UtcNow, currentUser.UserId);
        entity.ReviewNote = request.Accept ? null : "Đồng nghiệp không đồng ý.";
        await db.SaveChangesAsync(ct);
        if (!request.Accept)
        {
            await NotifyAsync(entity.EmployeeId, "Đơn đổi ca không được đồng ý", $"Đồng nghiệp không đồng ý đổi ca ngày {entity.WorkDate:dd/MM/yyyy}.", NotificationSeverity.Danger, entity.Id, ct);
            return;
        }

        EmployeeEntity owner = await PersonAsync(entity.EmployeeId, ct);
        await workflow.StartAsync(WorkflowEntityType.ShiftSwap, entity.Id, owner.CompanyId, ct);
        await notifications.NotifyAdminsAndApproverAsync(owner.DirectManagerId, "Đơn đổi ca chờ duyệt", $"{owner.FullName ?? owner.Code} xin đổi ca ngày {entity.WorkDate:dd/MM/yyyy}, đồng nghiệp đã đồng ý.",
            NotificationType.Attendance, NotificationSeverity.Info, Url, Target, entity.Id, owner.CompanyId, currentUser.UserId, ct);
    }

    public async Task CancelAsync(Guid id, CancellationToken ct)
    {
        Guid me = Me();
        ShiftSwapEntity entity = await db.ShiftSwapEntities.FirstOrDefaultAsync(x => x.Id == id && x.EmployeeId == me && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy đơn đổi ca.");
        if (!Open.Contains(entity.Status))
        {
            throw new BusinessException("Đơn này đã xong nên không hủy được.");
        }

        (entity.Status, entity.UpdatedAt) = (ShiftSwapStatus.Cancelled, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        await workflow.CancelAsync(WorkflowEntityType.ShiftSwap, id, ct);
    }

    public async Task<bool> ReviewAsync(ReviewShiftSwapCommand request, CancellationToken ct)
    {
        ShiftSwapEntity entity = await db.ShiftSwapEntities.FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy đơn đổi ca.");
        if (entity.Status != ShiftSwapStatus.Submitted)
        {
            throw new BusinessException("Chỉ duyệt được đơn đang chờ duyệt.");
        }

        if (!request.Approve && string.IsNullOrWhiteSpace(request.Note))
        {
            throw new BusinessException("Vui lòng nhập lý do từ chối.");
        }

        if (currentUser.EmployeeId == entity.PeerEmployeeId && !currentUser.IsAdmin)
        {
            throw AppException.Forbidden("Bạn là người đổi ca nên không duyệt đơn này được.");
        }

        List<Move> moves = request.Approve ? await PlanAsync(entity, ct) : [];
        bool final = await workflow.DecideAsync(WorkflowEntityType.ShiftSwap, entity.Id, request.Approve, request.Note, ct);
        if (request.Approve && !final)
        {
            return true;
        }

        foreach (Move move in moves)
        {
            List<WorkScheduledEmployeeEntity> old = await db.WorkScheduledEmployeeEntities.Where(x => !x.IsDeleted && x.EmployeeId == move.EmployeeId && x.WorkDate == move.Date).ToListAsync(ct);
            old.ForEach(x => (x.IsDeleted, x.UpdatedAt, x.UpdatedBy) = (true, DateTime.UtcNow, currentUser.UserId));
            if (move.Slot is { } slot)
            {
                db.WorkScheduledEmployeeEntities.Add(new WorkScheduledEmployeeEntity
                {
                    EmployeeId = move.EmployeeId,
                    WorkDate = move.Date,
                    ShiftMasterId = slot.ShiftMasterId,
                    ShiftId = slot.ShiftId,
                    BranchId = slot.BranchId,
                    Note = $"Đổi ca {entity.Code}",
                    CreatedBy = currentUser.UserId ?? Guid.Empty,
                });
            }
        }

        (entity.Status, entity.ApproverId, entity.ReviewedAt) = (request.Approve ? ShiftSwapStatus.Approved : ShiftSwapStatus.Rejected, currentUser.EmployeeId, DateTime.UtcNow);
        (entity.ReviewNote, entity.UpdatedAt, entity.UpdatedBy) = (request.Note?.Trim(), DateTime.UtcNow, currentUser.UserId);
        await db.SaveChangesAsync(ct);
        foreach (Guid id in new[] { entity.EmployeeId, entity.PeerEmployeeId })
        {
            await NotifyAsync(id, request.Approve ? "Đơn đổi ca đã được duyệt" : "Đơn đổi ca bị từ chối",
                $"Đơn đổi ca ngày {entity.WorkDate:dd/MM/yyyy} {(request.Approve ? "đã được duyệt, lịch của bạn đã đổi." : $"bị từ chối. Lý do: {request.Note}")}", request.Approve ? NotificationSeverity.Success : NotificationSeverity.Danger, entity.Id, ct);
        }

        return true;
    }

    public async Task<PagedResult<ShiftSwapDto>> PageAsync(ShiftSwapPageQuery request, CancellationToken ct)
        => await PageAsync(await Filter(request).ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.OperateShiftSwapView, ct), request, ct);

    public async Task<PagedResult<ShiftSwapDto>> MineAsync(ShiftSwapPageQuery request, CancellationToken ct)
    {
        Guid me = Me();
        return await PageAsync(Filter(request).Where(x => x.EmployeeId == me || x.PeerEmployeeId == me), request, ct);
    }

    private IQueryable<ShiftSwapEntity> Filter(ShiftSwapPageQuery request)
        => db.ShiftSwapEntities.AsNoTracking().Where(x => !x.IsDeleted && (request.Status == null || request.Status == "" || x.Status == request.Status));

    private async Task<PagedResult<ShiftSwapDto>> PageAsync(IQueryable<ShiftSwapEntity> query, ShiftSwapPageQuery request, CancellationToken ct)
    {
        int total = await query.CountAsync(ct);
        List<ShiftSwapEntity> rows = await query.Include(x => x.Employee).Include(x => x.PeerEmployee).OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((request.PageIndex - 1) * request.PageSize).Take(request.PageSize).ToListAsync(ct);
        List<DateOnly> days = [.. rows.SelectMany(x => new[] { x.WorkDate, x.PeerWorkDate ?? x.WorkDate })];
        ShiftCalendar? calendar = rows.Count == 0 ? null
            : await ShiftCalendar.LoadAsync(db, [.. rows.SelectMany(x => new[] { x.EmployeeId, x.PeerEmployeeId }).Distinct()], days.Min(), days.Max(), ct);
        Guid? me = currentUser.EmployeeId;
        return new PagedResult<ShiftSwapDto>([.. rows.Select(x => new ShiftSwapDto(
            x.Id, x.Code, x.EmployeeId, x.Employee!.Code, x.Employee.FullName, x.WorkDate, Open.Contains(x.Status) ? Text(calendar!.Get(x.EmployeeId, x.WorkDate)) : null,
            x.PeerEmployeeId, x.PeerEmployee!.Code, x.PeerEmployee.FullName, x.PeerWorkDate, x.PeerWorkDate is { } day && Open.Contains(x.Status) ? Text(calendar!.Get(x.PeerEmployeeId, day)) : null,
            x.Reason, x.Status, x.ReviewNote, x.CreatedAt, x.Status == ShiftSwapStatus.WaitingPeer && x.PeerEmployeeId == me, x.EmployeeId == me))], total, request.PageIndex, request.PageSize);
    }

    private sealed record Move(Guid EmployeeId, DateOnly Date, ShiftSlot? Slot);

    /// <summary>Lịch mới của hai người nếu đơn được duyệt. Báo lỗi khi đổi xong có người trùng ca, đang nghỉ phép hoặc nghỉ giữa hai ca dưới 12 giờ.</summary>
    private async Task<List<Move>> PlanAsync(ShiftSwapEntity swap, CancellationToken ct)
    {
        DateOnly today = BusinessDateHelper.Today(), day = swap.WorkDate, back = swap.PeerWorkDate ?? day;
        if (day < today || back < today || day > today.AddDays(90) || back > today.AddDays(90))
        {
            throw new BusinessException("Chỉ đổi ca từ hôm nay đến 90 ngày tới.");
        }

        Guid me = swap.EmployeeId, peer = swap.PeerEmployeeId;
        ShiftCalendar calendar = await ShiftCalendar.LoadAsync(db, [me, peer], (day < back ? day : back).AddDays(-1), (day > back ? day : back).AddDays(1), ct);
        ShiftSlot mine = Swappable(calendar.Get(me, day), day, "Người xin đổi");
        ShiftSlot? theirs = swap.PeerWorkDate is null ? null : Swappable(calendar.Get(peer, back), back, "Đồng nghiệp");
        List<Move> moves;
        if (theirs is not null && back == day)
        {
            if (mine.ShiftMasterId == theirs.ShiftMasterId && mine.ShiftId == theirs.ShiftId && mine.BranchId == theirs.BranchId)
            {
                throw new BusinessException("Hai người cùng ca trong ngày đó nên không cần đổi.");
            }

            moves = [new(me, day, theirs), new(peer, day, mine)];
        }
        else
        {
            // Bỏ được ca của một ngày thì ngày đó không được có ca mặc định, nếu không hệ thống vẫn chờ người đó đi làm
            CanLeave(me, day, mine);
            MustBeFree(peer, day);
            moves = [new(me, day, null), new(peer, day, mine)];
            if (theirs is not null)
            {
                CanLeave(peer, back, theirs);
                MustBeFree(me, back);
                moves.AddRange([new(peer, back, null), new(me, back, theirs)]);
            }
        }

        moves.ForEach(x => calendar.Set(x.EmployeeId, x.Date, x.Slot));
        List<DateOnly> days = [day, back];
        if (await db.TimekeepingEntities.AnyAsync(x => !x.IsDeleted && x.CheckInAt != null && days.Contains(x.WorkDate) && (x.EmployeeId == me || x.EmployeeId == peer)
            && ((x.WorkDate == day) || swap.PeerWorkDate != null), ct))
        {
            throw new BusinessException("Đã có người chấm công trong ngày này nên không đổi ca được nữa.");
        }

        foreach (Move move in moves.Where(x => x.Slot is not null))
        {
            string who = move.EmployeeId == me ? "Người xin đổi" : "Đồng nghiệp";
            if (await rules.HasApprovedLeaveAsync(move.EmployeeId, move.Date, ct))
            {
                throw new BusinessException($"{who} đang nghỉ phép ngày {move.Date:dd/MM/yyyy}.");
            }

            if (!calendar.HasRest(move.EmployeeId, move.Date, move.Slot!))
            {
                throw new BusinessException($"{who} sẽ không đủ 12 giờ nghỉ giữa hai ca quanh ngày {move.Date:dd/MM/yyyy}.");
            }
        }

        return moves;

        void CanLeave(Guid id, DateOnly date, ShiftSlot slot)
        {
            if (slot.ScheduleId is null || calendar.Default(id, date) is not null)
            {
                throw new BusinessException($"Ca ngày {date:dd/MM/yyyy} là ca cố định hằng tuần, chỉ đổi được với người có ca khác trong cùng ngày.");
            }
        }

        void MustBeFree(Guid id, DateOnly date)
        {
            if (calendar.Get(id, date) is { } busy)
            {
                throw new BusinessException($"{(id == me ? "Người xin đổi" : "Đồng nghiệp")} đã có {busy.Name} ngày {date:dd/MM/yyyy}.");
            }
        }
    }

    private static ShiftSlot Swappable(ShiftSlot? slot, DateOnly date, string who)
        => slot is null ? throw new BusinessException($"{who} không có ca ngày {date:dd/MM/yyyy}.")
            : slot.ShiftMasterId is null ? throw new BusinessException($"{who} làm giờ hành chính ngày {date:dd/MM/yyyy} nên không có ca để đổi.") : slot;

    private static string? Text(ShiftSlot? slot) => slot is null ? null : $"{slot.Name} ({slot.Start:HH:mm} - {slot.End:HH:mm})";

    private async Task<EmployeeEntity> PersonAsync(Guid id, CancellationToken ct)
        => await db.EmployeeEntities.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) ?? throw new BusinessException("Không tìm thấy nhân viên.");

    private Task NotifyAsync(Guid employeeId, string title, string content, string severity, Guid id, CancellationToken ct)
        => notifications.CreateNotifyForEmployeeAsync(employeeId, title, content, NotificationType.Attendance, severity, Url, Target, id, currentUser.UserId, ct);

    private Guid Me() => currentUser.EmployeeId is { } id && id != Guid.Empty ? id : throw new BusinessException("Tài khoản chưa gắn với hồ sơ nhân viên.");
}
