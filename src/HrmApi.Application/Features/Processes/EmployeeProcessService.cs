using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.Common.Services;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Permission;
using HrmApi.Domain.Entities.Process;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Processes;

public sealed class ProcessTemplateItemInput
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Assignee { get; set; }
    public Guid? AssigneeEmployeeId { get; set; }
    public int DueOffsetDays { get; set; }
}

public sealed class SaveProcessTemplateRequest
{
    public Guid? Id { get; set; }
    public string? Name { get; set; }
    public string? Kind { get; set; }
    public Guid? CompanyId { get; set; }
    public Guid? PositionMasterId { get; set; }
    public bool IsActive { get; set; } = true;
    public List<ProcessTemplateItemInput> Items { get; set; } = [];
}

public sealed record ProcessTemplateDto(
    Guid Id, string Name, string Kind, Guid? CompanyId, Guid? PositionMasterId, string? PositionName, bool IsActive, IReadOnlyList<ProcessTemplateItemInput> Items);

public sealed class ProcessPageQuery : PagedRequest
{
    public string? Kind { get; set; }
    public string? Status { get; set; }
    public Guid? EmployeeId { get; set; }
}

public sealed record ProcessTaskDto(
    Guid Id, Guid ProcessId, string Title, string? Description, string Assignee, Guid? AssigneeEmployeeId, string? AssigneeName, DateOnly DueDate, string Action,
    DateTime? DoneAt, string? Note, bool IsOverdue, string? EmployeeName, string? Kind);

public sealed record ProcessDto(
    Guid Id, Guid EmployeeId, string EmployeeCode, string? EmployeeName, string Kind, DateOnly AnchorDate, string Status, int Total, int Done, int Overdue,
    IReadOnlyList<ProcessTaskDto>? Tasks, IReadOnlyList<string>? OpenAssets);

public sealed class CompleteTaskRequest
{
    public Guid Id { get; set; }
    public bool Done { get; set; } = true;
    public string? Note { get; set; }
}

/// <summary>
/// Quy trình nhận việc và nghỉ việc. Tự mở theo ngày vào làm và ngày nghỉ của nhân viên, bất kể hồ sơ được sửa từ màn hình, Excel hay chấm dứt hợp đồng.
/// Nghỉ việc luôn có hai việc của hệ thống: thu hồi tài sản và khóa tài khoản.
/// </summary>
public sealed class EmployeeProcessService(IApplicationDbContext db, ICurrentUserService currentUser, IDataScopeService dataScope, INotificationService notifications)
{
    /// <summary>Chỉ tự mở cho người mới vào hoặc mới nghỉ trong khoảng này, để không dựng lại quy trình cho dữ liệu cũ.</summary>
    private const int LookBackDays = 14;
    private const string TargetType = "EMPLOYEE_PROCESS";
    private const string AdminUrl = "/human-resource/process";

    public async Task<List<ProcessTemplateDto>> TemplatesAsync(CancellationToken ct)
        => [.. (await db.ProcessTemplateEntities.AsNoTracking().Include(x => x.PositionMaster).Include(x => x.Items).Where(x => !x.IsDeleted)
            .OrderBy(x => x.Kind).ThenBy(x => x.Name).ToListAsync(ct))
            .Select(x => new ProcessTemplateDto(x.Id, x.Name, x.Kind, x.CompanyId, x.PositionMasterId, x.PositionMaster?.Name, x.IsActive,
                [.. x.Items.OrderBy(i => i.Order).Select(i => new ProcessTemplateItemInput
                {
                    Title = i.Title, Description = i.Description, Assignee = i.Assignee, AssigneeEmployeeId = i.AssigneeEmployeeId, DueOffsetDays = i.DueOffsetDays,
                })]))];

    public async Task<Guid> SaveTemplateAsync(SaveProcessTemplateRequest request, CancellationToken ct)
    {
        string kind = Kind(request.Kind);
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new BusinessException("Vui lòng nhập tên mẫu.");
        }

        if (request.Items.Count is 0 or > 100)
        {
            throw new BusinessException("Mẫu cần từ 1 đến 100 việc.");
        }

        ProcessTemplateEntity? template = request.Id is { } id
            ? await db.ProcessTemplateEntities.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy mẫu.")
            : null;
        if (request.IsActive && await db.ProcessTemplateEntities.AnyAsync(x => !x.IsDeleted && x.IsActive && x.Kind == kind && x.CompanyId == request.CompanyId
            && x.PositionMasterId == request.PositionMasterId && (template == null || x.Id != template.Id), ct))
        {
            throw new BusinessException("Đã có mẫu đang dùng cho đúng chức vụ này. Hãy sửa mẫu đó hoặc ngừng dùng trước.");
        }

        if (template is null)
        {
            db.ProcessTemplateEntities.Add(template = new ProcessTemplateEntity { CreatedBy = currentUser.UserId ?? Guid.Empty });
        }
        else
        {
            db.ProcessTemplateItemEntities.RemoveRange(template.Items);
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = currentUser.UserId;
        }

        template.Name = request.Name.Trim();
        template.Kind = kind;
        template.CompanyId = request.CompanyId;
        template.PositionMasterId = request.PositionMasterId;
        template.IsActive = request.IsActive;
        for (int i = 0; i < request.Items.Count; i++)
        {
            ProcessTemplateItemInput item = request.Items[i];
            string assignee = item.Assignee?.Trim().ToUpperInvariant() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(item.Title) || !ProcessAssignee.All.Contains(assignee))
            {
                throw new BusinessException($"Việc thứ {i + 1} chưa có tên hoặc người làm.");
            }

            if (assignee == ProcessAssignee.Person && !await db.EmployeeEntities.AnyAsync(x => x.Id == item.AssigneeEmployeeId && !x.IsDeleted, ct))
            {
                throw new BusinessException($"Việc \"{item.Title.Trim()}\" chưa chọn người làm.");
            }

            db.ProcessTemplateItemEntities.Add(new ProcessTemplateItemEntity
            {
                TemplateId = template.Id,
                Order = i + 1,
                Title = item.Title.Trim(),
                Description = string.IsNullOrWhiteSpace(item.Description) ? null : item.Description.Trim(),
                Assignee = assignee,
                AssigneeEmployeeId = assignee == ProcessAssignee.Person ? item.AssigneeEmployeeId : null,
                DueOffsetDays = Math.Clamp(item.DueOffsetDays, -365, 365),
            });
        }

        await db.SaveChangesAsync(ct);
        return template.Id;
    }

    public async Task DeleteTemplateAsync(Guid id, CancellationToken ct)
    {
        ProcessTemplateEntity template = await db.ProcessTemplateEntities.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy mẫu.");
        template.IsDeleted = true;
        template.UpdatedAt = DateTime.UtcNow;
        template.UpdatedBy = currentUser.UserId;
        await db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<ProcessDto>> PageAsync(ProcessPageQuery request, CancellationToken ct)
    {
        DateOnly today = BusinessDateHelper.Today();
        IQueryable<EmployeeProcessEntity> query = await db.EmployeeProcessEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && (request.Kind == null || request.Kind == "" || x.Kind == request.Kind)
                && (request.Status == null || request.Status == "" || x.Status == request.Status) && (request.EmployeeId == null || x.EmployeeId == request.EmployeeId))
            .ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.HrProcessView, ct);
        int total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.Status == ProcessStatus.Open ? 0 : 1).ThenByDescending(x => x.AnchorDate).ThenBy(x => x.Id)
            .Skip((request.PageIndex - 1) * request.PageSize).Take(request.PageSize)
            .Select(x => new ProcessDto(x.Id, x.EmployeeId, x.Employee!.Code, x.Employee.FullName, x.Kind, x.AnchorDate, x.Status, x.Tasks.Count,
                x.Tasks.Count(t => t.DoneAt != null), x.Tasks.Count(t => t.DoneAt == null && t.DueDate < today), null, null)).ToListAsync(ct);
        return new PagedResult<ProcessDto>(rows, total, request.PageIndex, request.PageSize);
    }

    public async Task<ProcessDto> DetailAsync(Guid id, CancellationToken ct)
    {
        EmployeeProcessEntity process = await (await db.EmployeeProcessEntities.AsNoTracking().Where(x => x.Id == id && !x.IsDeleted)
                .ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.HrProcessView, ct))
            .Include(x => x.Employee).Include(x => x.Tasks).ThenInclude(x => x.AssigneeEmployee).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Không tìm thấy quy trình.");
        DateOnly today = BusinessDateHelper.Today();
        List<ProcessTaskDto> tasks = [.. process.Tasks.OrderBy(x => x.DueDate).ThenBy(x => x.Order).Select(x => ToDto(x, process, today))];
        return new ProcessDto(process.Id, process.EmployeeId, process.Employee!.Code, process.Employee.FullName, process.Kind, process.AnchorDate, process.Status, tasks.Count,
            tasks.Count(x => x.DoneAt != null), tasks.Count(x => x.IsOverdue), tasks, process.Kind == ProcessKind.Offboarding ? await OpenAssetsAsync(process.EmployeeId, ct) : null);
    }

    /// <summary>Việc của người đang đăng nhập: việc giao đích danh, thêm việc của nhân sự khi có quyền quản lý quy trình.</summary>
    public async Task<List<ProcessTaskDto>> MyTasksAsync(bool includeDone, CancellationToken ct)
    {
        Guid? me = currentUser.EmployeeId;
        bool hr = currentUser.HasPermission(PermissionCodes.HrProcessManage);
        DateOnly today = BusinessDateHelper.Today();
        List<EmployeeProcessTaskEntity> tasks = await db.EmployeeProcessTaskEntities.AsNoTracking().Include(x => x.Process).ThenInclude(x => x!.Employee).Include(x => x.AssigneeEmployee)
            .Where(x => x.Process!.Status != ProcessStatus.Cancelled && !x.Process.IsDeleted && x.Action != ProcessAction.LockAccount && (includeDone || x.DoneAt == null)
                && ((me != null && x.AssigneeEmployeeId == me) || (hr && x.AssigneeEmployeeId == null)))
            .OrderBy(x => x.DoneAt != null).ThenBy(x => x.DueDate).ThenBy(x => x.Order).Take(200).ToListAsync(ct);
        return [.. tasks.Select(x => ToDto(x, x.Process!, today))];
    }

    public async Task CompleteAsync(CompleteTaskRequest request, CancellationToken ct)
    {
        EmployeeProcessTaskEntity task = await db.EmployeeProcessTaskEntities.Include(x => x.Process).ThenInclude(x => x!.Tasks)
            .FirstOrDefaultAsync(x => x.Id == request.Id && !x.Process!.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy việc.");
        bool mine = currentUser.EmployeeId is { } me && task.AssigneeEmployeeId == me;
        if (!mine && !(currentUser.HasPermission(PermissionCodes.HrProcessManage)
            && await db.CanViewEmployeeAsync(task.Process!.EmployeeId, dataScope, PermissionCodes.HrProcessManage, ct)))
        {
            throw AppException.Forbidden("Việc này không giao cho bạn.");
        }

        if (task.Process!.Status == ProcessStatus.Cancelled)
        {
            throw new BusinessException("Quy trình đã hủy.");
        }

        if (task.Action == ProcessAction.LockAccount)
        {
            throw new BusinessException("Hệ thống tự khóa tài khoản sau ngày làm việc cuối.");
        }

        if (request.Done && task.Action == ProcessAction.ReturnAssets && await OpenAssetsAsync(task.Process.EmployeeId, ct) is { Count: > 0 } assets)
        {
            throw new BusinessException($"Nhân viên còn giữ {assets.Count} tài sản: {string.Join(", ", assets.Take(5))}. Hãy lập phiếu trả trước.");
        }

        task.DoneAt = request.Done ? task.DoneAt ?? DateTime.UtcNow : null;
        task.DoneByUserId = request.Done ? currentUser.UserId : null;
        task.Note = string.IsNullOrWhiteSpace(request.Note) ? task.Note : request.Note.Trim();
        task.UpdatedAt = DateTime.UtcNow;
        Close(task.Process);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> StartAsync(Guid employeeId, string? kindInput, DateOnly? date, CancellationToken ct)
    {
        string kind = Kind(kindInput);
        EmployeeEntity employee = await db.EmployeeEntities.Include(x => x.Position).FirstOrDefaultAsync(x => x.Id == employeeId && !x.IsDeleted, ct)
            ?? throw AppException.NotFound("Không tìm thấy nhân viên.");
        if (!await db.CanViewEmployeeAsync(employeeId, dataScope, PermissionCodes.HrProcessManage, ct))
        {
            throw AppException.Forbidden("Bạn không có quyền với nhân viên này.");
        }

        DateOnly anchor = date ?? (kind == ProcessKind.Onboarding ? DateOnly.FromDateTime(employee.JoinDate)
            : employee.ResignationDate is { } r ? DateOnly.FromDateTime(r) : throw new BusinessException("Hãy nhập ngày làm việc cuối."));
        if (await db.EmployeeProcessEntities.AnyAsync(x => x.EmployeeId == employeeId && !x.IsDeleted && x.Kind == kind
            && (x.Status == ProcessStatus.Open || (x.AnchorDate == anchor && x.Status != ProcessStatus.Cancelled)), ct))
        {
            throw new BusinessException("Nhân viên đã có quy trình này.");
        }

        return await OpenAsync(employee, kind, anchor, false, ct) ?? throw new BusinessException("Chưa có mẫu nhận việc cho chức vụ này.");
    }

    public async Task CancelAsync(Guid id, CancellationToken ct)
    {
        EmployeeProcessEntity process = await db.EmployeeProcessEntities.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy quy trình.");
        if (!await db.CanViewEmployeeAsync(process.EmployeeId, dataScope, PermissionCodes.HrProcessManage, ct))
        {
            throw AppException.Forbidden("Bạn không có quyền với nhân viên này.");
        }

        process.Status = process.Status == ProcessStatus.Open ? ProcessStatus.Cancelled : throw new BusinessException("Chỉ hủy được quy trình đang làm.");
        process.UpdatedAt = DateTime.UtcNow;
        process.UpdatedBy = currentUser.UserId;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Tác vụ nền: mở quy trình mới, đổi theo ngày nghỉ, khóa tài khoản, nhắc việc tới hạn. Trả số lời nhắc đã gửi.</summary>
    public async Task<int> RunAsync(CancellationToken ct, DateOnly? on = null)
    {
        DateOnly today = on ?? BusinessDateHelper.Today();
        DateTime since = today.AddDays(-LookBackDays).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        List<EmployeeEntity> joined = await db.EmployeeEntities.Include(x => x.Position)
            .Where(x => !x.IsDeleted && x.ResignationDate == null && x.JoinDate >= since
                && !db.EmployeeProcessEntities.Any(p => p.EmployeeId == x.Id && !p.IsDeleted && p.Kind == ProcessKind.Onboarding)).ToListAsync(ct);
        foreach (EmployeeEntity employee in joined)
        {
            await OpenAsync(employee, ProcessKind.Onboarding, DateOnly.FromDateTime(employee.JoinDate), true, ct);
        }

        // Đổi hoặc bỏ ngày nghỉ thì quy trình đang làm đi theo
        List<EmployeeProcessEntity> leaving = await db.EmployeeProcessEntities.Include(x => x.Employee).Include(x => x.Tasks)
            .Where(x => !x.IsDeleted && x.Kind == ProcessKind.Offboarding && x.Status == ProcessStatus.Open).ToListAsync(ct);
        foreach (EmployeeProcessEntity process in leaving)
        {
            if (process.Employee!.ResignationDate is not { } last)
            {
                // Quy trình mở tay trước khi hồ sơ có ngày nghỉ thì để yên tới hết ngày cuối
                if (process.AnchorDate < today || process.CreatedBy == Guid.Empty)
                {
                    // Nhân viên không nghỉ nữa: bỏ hẳn để lần sau nghỉ thật thì mở quy trình mới
                    process.Status = ProcessStatus.Cancelled;
                    process.IsDeleted = true;
                }

                continue;
            }

            int shift = DateOnly.FromDateTime(last).DayNumber - process.AnchorDate.DayNumber;
            if (shift != 0)
            {
                DateOnly moved = process.AnchorDate.AddDays(shift);
                foreach (EmployeeProcessEntity other in await db.EmployeeProcessEntities.Where(x => x.EmployeeId == process.EmployeeId && x.Kind == process.Kind
                    && x.AnchorDate == moved && !x.IsDeleted).ToListAsync(ct))
                {
                    other.IsDeleted = true;
                }

                await db.SaveChangesAsync(ct);
                process.AnchorDate = moved;
                foreach (EmployeeProcessTaskEntity task in process.Tasks.Where(x => x.DoneAt == null))
                {
                    task.DueDate = task.DueDate.AddDays(shift);
                    task.RemindedOn = null;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        List<EmployeeEntity> resigned = await db.EmployeeEntities.Include(x => x.Position)
            .Where(x => !x.IsDeleted && x.ResignationDate != null && x.ResignationDate >= since
                && !db.EmployeeProcessEntities.Any(p => p.EmployeeId == x.Id && !p.IsDeleted && p.Kind == ProcessKind.Offboarding && p.Status != ProcessStatus.Cancelled)).ToListAsync(ct);
        foreach (EmployeeEntity employee in resigned)
        {
            await OpenAsync(employee, ProcessKind.Offboarding, DateOnly.FromDateTime(employee.ResignationDate!.Value), true, ct);
        }

        await LockAccountsAsync(today, ct);
        return await RemindAsync(today, ct);
    }

    private async Task LockAccountsAsync(DateOnly today, CancellationToken ct)
    {
        List<EmployeeProcessTaskEntity> tasks = await db.EmployeeProcessTaskEntities.Include(x => x.Process).ThenInclude(x => x!.Tasks)
            .Include(x => x.Process).ThenInclude(x => x!.Employee)
            .Where(x => x.Action == ProcessAction.LockAccount && x.DoneAt == null && x.Process!.Status == ProcessStatus.Open && x.Process.AnchorDate < today
                && x.Process.Employee!.ResignationDate != null).ToListAsync(ct);
        foreach (EmployeeProcessTaskEntity task in tasks)
        {
            DateTime now = DateTime.UtcNow;
            Guid employeeId = task.Process!.EmployeeId;
            // Tài khoản quản trị không tự khóa, để không ai bị nhốt ngoài hệ thống
            List<UserEntity> users = await db.UserEntities.Where(x => x.EmployeeId == employeeId && !x.IsDeleted && x.Type != UserType.Admin).ToListAsync(ct);
            foreach (UserEntity user in users)
            {
                user.IsActive = false;
                user.UpdatedAt = now;
            }

            List<Guid> ids = [.. users.Select(x => x.Id)];
            foreach (UserTokenEntity token in await db.UserTokenEntities.Where(x => ids.Contains(x.UserId) && x.RevokedAt == null).ToListAsync(ct))
            {
                token.RevokedAt = now;
            }

            task.DoneAt = now;
            task.Note = users.Count == 0 ? "Nhân viên không có tài khoản để khóa." : "Hệ thống đã khóa tài khoản và đăng xuất mọi thiết bị.";
            Close(task.Process);
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task<int> RemindAsync(DateOnly today, CancellationToken ct)
    {
        // Nhắc vào ngày tới hạn, sau đó ba ngày một lần
        DateOnly again = today.AddDays(-3);
        List<EmployeeProcessTaskEntity> tasks = await db.EmployeeProcessTaskEntities.Include(x => x.Process).ThenInclude(x => x!.Employee)
            .Where(x => x.DoneAt == null && x.Action != ProcessAction.LockAccount && x.DueDate <= today && (x.RemindedOn == null || x.RemindedOn <= again)
                && x.Process!.Status == ProcessStatus.Open && !x.Process.IsDeleted).ToListAsync(ct);
        foreach (var group in tasks.GroupBy(x => (x.ProcessId, x.AssigneeEmployeeId)))
        {
            EmployeeProcessEntity process = group.First().Process!;
            string title = process.Kind == ProcessKind.Onboarding ? "Việc nhận nhân viên mới tới hạn" : "Việc bàn giao nghỉ việc tới hạn";
            string content = $"{process.Employee!.FullName}: {string.Join("; ", group.OrderBy(x => x.Order).Select(x => x.Title))}";
            foreach (EmployeeProcessTaskEntity task in group)
            {
                task.RemindedOn = today;
            }

            await NotifyAsync(group.Key.AssigneeEmployeeId, process, title, content, NotificationSeverity.Warning, ct);
        }

        await db.SaveChangesAsync(ct);
        return tasks.Count;
    }

    private async Task<Guid?> OpenAsync(EmployeeEntity employee, string kind, DateOnly anchor, bool automatic, CancellationToken ct)
    {
        Guid? position = employee.Position?.PositionMasterId;
        ProcessTemplateEntity? template = await db.ProcessTemplateEntities.AsNoTracking().Include(x => x.Items)
            .Where(x => !x.IsDeleted && x.IsActive && x.Kind == kind && (x.CompanyId == null || x.CompanyId == employee.CompanyId)
                && (x.PositionMasterId == null || x.PositionMasterId == position))
            .OrderBy(x => x.PositionMasterId == null).ThenBy(x => x.CompanyId == null).FirstOrDefaultAsync(ct);
        if (template is null && kind == ProcessKind.Onboarding)
        {
            return null;
        }

        // Quy trình cùng ngày đã hủy trước đó thì mở lại thay vì tạo trùng
        EmployeeProcessEntity? old = await db.EmployeeProcessEntities.Include(x => x.Tasks).FirstOrDefaultAsync(
            x => !x.IsDeleted && x.EmployeeId == employee.Id && x.Kind == kind && x.AnchorDate == anchor, ct);
        if (old is not null)
        {
            if (old.Status == ProcessStatus.Cancelled && !automatic)
            {
                old.Status = ProcessStatus.Open;
                await db.SaveChangesAsync(ct);
            }

            return old.Id;
        }

        EmployeeProcessEntity process = new() { EmployeeId = employee.Id, Kind = kind, AnchorDate = anchor, Status = ProcessStatus.Open, CreatedBy = automatic ? Guid.Empty : currentUser.UserId ?? Guid.Empty };
        List<EmployeeProcessTaskEntity> tasks = [.. (template?.Items ?? []).OrderBy(x => x.Order).Select(x => new EmployeeProcessTaskEntity
        {
            ProcessId = process.Id,
            Order = x.Order,
            Title = x.Title,
            Description = x.Description,
            Assignee = x.Assignee,
            AssigneeEmployeeId = x.Assignee switch
            {
                ProcessAssignee.Employee => employee.Id,
                ProcessAssignee.Manager => employee.DirectManagerId,
                ProcessAssignee.Person => x.AssigneeEmployeeId,
                _ => null,
            },
            DueDate = anchor.AddDays(x.DueOffsetDays),
            Action = ProcessAction.None,
        })];
        if (kind == ProcessKind.Offboarding)
        {
            tasks.Add(System("Thu hồi tài sản đã cấp", ProcessAction.ReturnAssets, 900));
            tasks.Add(System("Khóa tài khoản sau ngày làm việc cuối", ProcessAction.LockAccount, 901));
        }

        db.EmployeeProcessEntities.Add(process);
        db.EmployeeProcessTaskEntities.AddRange(tasks);
        await db.SaveChangesAsync(ct);
        foreach (var group in tasks.Where(x => x.Action != ProcessAction.LockAccount).GroupBy(x => x.AssigneeEmployeeId))
        {
            process.Employee = employee;
            await NotifyAsync(group.Key, process, kind == ProcessKind.Onboarding ? $"Nhận việc: {employee.FullName}" : $"Nghỉ việc: {employee.FullName}",
                $"Bạn có {group.Count()} việc cần làm, hạn đầu tiên {group.Min(x => x.DueDate):dd/MM/yyyy}.", NotificationSeverity.Info, ct);
        }

        return process.Id;

        EmployeeProcessTaskEntity System(string title, string action, int order)
            => new() { ProcessId = process.Id, Order = order, Title = title, Assignee = ProcessAssignee.Hr, DueDate = anchor, Action = action };
    }

    private Task NotifyAsync(Guid? employeeId, EmployeeProcessEntity process, string title, string content, string severity, CancellationToken ct)
        => employeeId is { } id
            ? notifications.CreateNotifyForEmployeeAsync(id, title, content, NotificationType.System, severity, "/my-tasks", TargetType, process.Id, cancellationToken: ct)
            : notifications.NotifyAdminsAsync(title, content, NotificationType.System, severity, AdminUrl, TargetType, process.Id, process.Employee?.CompanyId, cancellationToken: ct);

    private async Task<List<string>> OpenAssetsAsync(Guid employeeId, CancellationToken ct)
        => await db.AssetAssignmentEntities.AsNoTracking().Where(x => x.EmployeeId == employeeId && !x.IsDeleted && x.ReturnedAt == null)
            .Select(x => x.Asset!.Code + " " + x.Asset.Name).ToListAsync(ct);

    private static void Close(EmployeeProcessEntity process)
    {
        bool done = process.Tasks.All(x => x.DoneAt != null);
        process.Status = done ? ProcessStatus.Done : ProcessStatus.Open;
        process.CompletedAt = done ? DateTime.UtcNow : null;
        process.UpdatedAt = DateTime.UtcNow;
    }

    private static ProcessTaskDto ToDto(EmployeeProcessTaskEntity x, EmployeeProcessEntity process, DateOnly today) => new(
        x.Id, x.ProcessId, x.Title, x.Description, x.Assignee, x.AssigneeEmployeeId, x.AssigneeEmployee?.FullName, x.DueDate, x.Action, x.DoneAt, x.Note,
        x.DoneAt == null && x.DueDate < today, process.Employee?.FullName, process.Kind);

    private static string Kind(string? value)
        => value?.Trim().ToUpperInvariant() is { } kind && ProcessKind.All.Contains(kind) ? kind : throw new BusinessException("Loại quy trình phải là nhận việc hoặc nghỉ việc.");
}
