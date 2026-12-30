using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Services;
using HrmApi.Application.DTOs.Notification;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.ShiftPlans;

/// <summary>Số người cần của một ca trong tuần. <see cref="Counts"/> gồm 7 số, từ Thứ Hai đến Chủ Nhật.</summary>
public sealed class ShiftDemandDto
{
    public Guid ShiftMasterId { get; set; }
    public string? ShiftName { get; set; }
    public Guid? BranchId { get; set; }
    public string? BranchName { get; set; }
    public Guid? DepartmentId { get; set; }
    public string? DepartmentName { get; set; }
    public List<int> Counts { get; set; } = [];
}

public sealed class ShiftPlanRequest
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? DepartmentId { get; set; }

    /// <summary>Chỉ xếp người đã đăng ký ca đó.</summary>
    public bool OnlyRegistered { get; set; }
    public bool Save { get; set; }
}

public sealed record ShiftPlanRow(DateOnly WorkDate, Guid ShiftMasterId, string ShiftName, Guid EmployeeId, string EmployeeCode, string? EmployeeName, bool Registered);

public sealed record ShiftPlanGap(DateOnly WorkDate, string ShiftName, string? Place, int Required, int Filled);

public sealed record ShiftPlanResult(bool Saved, IReadOnlyList<ShiftPlanRow> Rows, IReadOnlyList<ShiftPlanGap> Gaps);

public sealed class DateRangeRequest
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
}

public sealed record ShiftRegistrationDto(Guid Id, DateOnly WorkDate, Guid ShiftMasterId, string ShiftName, TimeSpan StartTime, TimeSpan EndTime, string Status, string? Note, string EmployeeCode, string? EmployeeName);

public sealed class RegisterShiftRequest
{
    public Guid ShiftMasterId { get; set; }
    public List<DateOnly> Dates { get; set; } = [];
    public string? Note { get; set; }
}

public sealed record MyShiftDto(DateOnly WorkDate, Guid? ShiftMasterId, string Name, DateTime Start, DateTime End);

public sealed record ShiftOptionDto(Guid Id, string Name, TimeSpan StartTime, TimeSpan EndTime);

/// <summary>Đăng ký ca và xếp ca tự động.</summary>
public sealed class ShiftPlanService(IApplicationDbContext db, ICurrentUserService currentUser, IDataScopeService dataScope, INotificationService notifications)
{
    private const int MaxDays = 31, MaxMinutesPerWeek = 48 * 60, MaxDaysPerWeek = 6;

    public async Task<List<ShiftDemandDto>> DemandsAsync(CancellationToken ct)
    {
        List<ShiftDemandEntity> rows = await db.ShiftDemandEntities.AsNoTracking().Include(x => x.ShiftMaster).Include(x => x.Branch).Include(x => x.Department).Where(x => !x.IsDeleted).ToListAsync(ct);
        return [.. rows.GroupBy(x => (x.ShiftMasterId, x.BranchId, x.DepartmentId)).Select(g =>
        {
            ShiftDemandEntity first = g.First();
            ShiftDemandDto dto = new()
            {
                ShiftMasterId = first.ShiftMasterId, ShiftName = first.ShiftMaster?.Name, BranchId = first.BranchId, BranchName = first.Branch?.Name,
                DepartmentId = first.DepartmentId, DepartmentName = first.Department?.Name, Counts = [0, 0, 0, 0, 0, 0, 0],
            };
            foreach (ShiftDemandEntity row in g)
            {
                dto.Counts[MondayIndex(row.DayOfWeek)] = row.Required;
            }

            return dto;
        }).OrderBy(x => x.BranchName).ThenBy(x => x.DepartmentName).ThenBy(x => x.ShiftName)];
    }

    /// <summary>Ghi đè cả tuần của một ca tại một nơi; bảy số 0 là bỏ nhu cầu.</summary>
    public async Task SaveDemandAsync(ShiftDemandDto request, CancellationToken ct)
    {
        if (request.Counts.Count != 7 || request.Counts.Any(x => x is < 0 or > 1000))
        {
            throw new BusinessException("Vui lòng nhập số người cần cho đủ 7 ngày, mỗi ngày từ 0 đến 1000.");
        }

        if (!await db.ShiftMasterEntities.AnyAsync(x => x.Id == request.ShiftMasterId && !x.IsDeleted, ct))
        {
            throw new BusinessException("Vui lòng chọn ca.");
        }

        db.ShiftDemandEntities.RemoveRange(await db.ShiftDemandEntities
            .Where(x => x.ShiftMasterId == request.ShiftMasterId && x.BranchId == request.BranchId && x.DepartmentId == request.DepartmentId).ToListAsync(ct));
        for (int i = 0; i < 7; i++)
        {
            if (request.Counts[i] > 0)
            {
                db.ShiftDemandEntities.Add(new ShiftDemandEntity
                {
                    ShiftMasterId = request.ShiftMasterId,
                    BranchId = request.BranchId,
                    DepartmentId = request.DepartmentId,
                    DayOfWeek = (DayOfWeek)((i + 1) % 7),
                    Required = request.Counts[i],
                    CreatedBy = currentUser.UserId ?? Guid.Empty,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Xếp người vào các ca còn thiếu, không đụng lịch đã có. Người có ca cố định hằng tuần không được xếp.
    /// Mỗi người nghỉ ít nhất 12 giờ giữa hai ca, làm tối đa 6 ngày và 48 giờ một tuần.
    /// Ưu tiên người đã đăng ký ca, rồi tới người đang có ít giờ nhất trong tuần.
    /// </summary>
    public async Task<ShiftPlanResult> PlanAsync(ShiftPlanRequest request, CancellationToken ct)
    {
        CheckRange(request.From, request.To);
        if (request.From < BusinessDateHelper.Today())
        {
            throw new BusinessException("Chỉ xếp ca từ hôm nay trở đi.");
        }

        List<ShiftDemandEntity> demands = await db.ShiftDemandEntities.AsNoTracking().Include(x => x.ShiftMaster).Include(x => x.Branch).Include(x => x.Department)
            .Where(x => !x.IsDeleted && x.ShiftMaster!.IsActive && !x.ShiftMaster.IsDeleted
                && (request.BranchId == null || x.BranchId == request.BranchId) && (request.DepartmentId == null || x.DepartmentId == request.DepartmentId)).ToListAsync(ct);
        if (demands.Count == 0)
        {
            throw new BusinessException("Chưa khai số người cần cho ca nào ở nơi này.");
        }

        List<EmployeeEntity> people = await (await db.EmployeeEntities.AsNoTracking()
            .Where(x => !x.IsDeleted).ApplyEmployeeDataScopeAsync(dataScope, PermissionCodes.OperateWorkScheduleCreate, ct)).OrderBy(x => x.Code).ToListAsync(ct);
        List<Guid> ids = [.. people.Select(x => x.Id)];
        DateOnly weekStart = Monday(request.From), weekEnd = Monday(request.To).AddDays(6);
        ShiftCalendar calendar = await ShiftCalendar.LoadAsync(db, ids, weekStart.AddDays(-1), weekEnd.AddDays(1), ct);
        HashSet<(Guid, DateOnly)> leaves = await LeavesAsync(ids, request.From, request.To, ct);
        List<ShiftRegistrationEntity> registrations = await db.ShiftRegistrationEntities
            .Where(x => !x.IsDeleted && x.Status == ShiftRegistrationStatus.Pending && x.WorkDate >= request.From && x.WorkDate <= request.To && ids.Contains(x.EmployeeId)).ToListAsync(ct);
        HashSet<(Guid, DateOnly, Guid)> wanted = [.. registrations.Select(x => (x.EmployeeId, x.WorkDate, x.ShiftMasterId))];

        // Giờ đã có trong tuần, gồm cả lịch xếp tay
        Dictionary<(Guid, DateOnly), (int Minutes, int Days)> load = [];
        foreach (Guid id in ids)
        {
            for (DateOnly day = weekStart; day <= weekEnd; day = day.AddDays(1))
            {
                if (calendar.HasRow(id, day) && calendar.Get(id, day) is { } slot)
                {
                    AddLoad(id, day, slot.Minutes);
                }
            }
        }

        List<ShiftPlanRow> rows = [];
        List<ShiftPlanGap> gaps = [];
        for (DateOnly day = request.From; day <= request.To; day = day.AddDays(1))
        {
            foreach (ShiftDemandEntity demand in demands.Where(x => x.DayOfWeek == day.DayOfWeek).OrderBy(x => x.ShiftMaster!.StartTime).ThenBy(x => x.Id))
            {
                ShiftMasterEntity master = demand.ShiftMaster!;
                List<EmployeeEntity> pool = [.. people.Where(x => (demand.BranchId is null || x.BranchId == demand.BranchId) && (demand.DepartmentId is null || x.DepartmentId == demand.DepartmentId)
                    && (master.CompanyId is null || x.CompanyId == master.CompanyId))];
                int filled = pool.Count(x => calendar.Get(x.Id, day)?.ShiftMasterId == master.Id);
                ShiftSlot slot = ShiftCalendar.Of(master, day, null, demand.BranchId);
                foreach (EmployeeEntity person in pool
                    .Where(x => Works(x, day) && !calendar.HasRow(x.Id, day) && !calendar.HasPattern(x.Id, day) && !leaves.Contains((x.Id, day)))
                    .OrderByDescending(x => wanted.Contains((x.Id, day, master.Id))).ThenBy(x => Load(x.Id, day).Minutes).ThenBy(x => x.Code))
                {
                    if (filled >= demand.Required)
                    {
                        break;
                    }

                    bool registered = wanted.Contains((person.Id, day, master.Id));
                    (int minutes, int days) = Load(person.Id, day);
                    if ((request.OnlyRegistered && !registered) || minutes + slot.Minutes > MaxMinutesPerWeek || days >= MaxDaysPerWeek || !RestOk(person.Id, day, slot))
                    {
                        continue;
                    }

                    calendar.Set(person.Id, day, slot);
                    AddLoad(person.Id, day, slot.Minutes);
                    rows.Add(new ShiftPlanRow(day, master.Id, master.Name, person.Id, person.Code, person.FullName, registered));
                    filled++;
                }

                if (filled < demand.Required)
                {
                    string place = string.Join(", ", new[] { demand.Branch?.Name, demand.Department?.Name }.Where(x => x is not null));
                    gaps.Add(new ShiftPlanGap(day, master.Name, place.Length == 0 ? null : place, demand.Required, filled));
                }
            }
        }

        if (request.Save && rows.Count > 0)
        {
            foreach (ShiftPlanRow row in rows)
            {
                db.WorkScheduledEmployeeEntities.Add(new WorkScheduledEmployeeEntity
                {
                    EmployeeId = row.EmployeeId,
                    ShiftMasterId = row.ShiftMasterId,
                    WorkDate = row.WorkDate,
                    BranchId = calendar.Get(row.EmployeeId, row.WorkDate)?.BranchId,
                    Note = "Xếp ca tự động",
                    CreatedBy = currentUser.UserId ?? Guid.Empty,
                });
            }

            HashSet<(Guid, DateOnly, Guid)> done = [.. rows.Select(x => (x.EmployeeId, x.WorkDate, x.ShiftMasterId))];
            foreach (ShiftRegistrationEntity item in registrations.Where(x => done.Contains((x.EmployeeId, x.WorkDate, x.ShiftMasterId))))
            {
                item.Status = ShiftRegistrationStatus.Scheduled;
                item.UpdatedAt = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(ct);
            Dictionary<Guid, Guid?> users = people.ToDictionary(x => x.Id, x => x.UserId);
            await notifications.SendManyAsync(rows.GroupBy(x => x.EmployeeId).Select(x => new CreateNotificationDto
            {
                UserId = users[x.Key] ?? x.Key,
                EmployeeId = x.Key,
                Title = "Bạn có lịch ca mới",
                Content = $"Bạn được xếp {x.Count()} ca từ {request.From:dd/MM} đến {request.To:dd/MM/yyyy}. Mở ứng dụng để xem lịch.",
                Type = NotificationType.Attendance,
                Severity = NotificationSeverity.Info,
                TargetType = "WORK_SCHEDULE",
                SenderId = currentUser.UserId,
            }), ct);
        }

        return new ShiftPlanResult(request.Save, rows, gaps);

        (int Minutes, int Days) Load(Guid id, DateOnly day) => load.GetValueOrDefault((id, Monday(day)));
        void AddLoad(Guid id, DateOnly day, int minutes) => load[(id, Monday(day))] = (Load(id, day).Minutes + minutes, Load(id, day).Days + 1);
        // Giờ của chức vụ không phải ca thật nên không tính khi xét giờ nghỉ
        bool RestOk(Guid id, DateOnly day, ShiftSlot slot)
            => (!Real(id, day.AddDays(-1)) || slot.Start - calendar.Get(id, day.AddDays(-1))!.End >= ShiftCalendar.MinRest)
                && (!Real(id, day.AddDays(1)) || calendar.Get(id, day.AddDays(1))!.Start - slot.End >= ShiftCalendar.MinRest);
        bool Real(Guid id, DateOnly day) => calendar.Get(id, day)?.ShiftMasterId is not null;
    }

    public async Task<List<ShiftRegistrationDto>> RegistrationsAsync(DateRangeRequest request, CancellationToken ct)
    {
        CheckRange(request.From, request.To);
        return await Map((await db.ShiftRegistrationEntities.AsNoTracking().Where(x => !x.IsDeleted && x.WorkDate >= request.From && x.WorkDate <= request.To)
            .ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.OperateWorkScheduleView, ct))).ToListAsync(ct);
    }

    public async Task<List<ShiftRegistrationDto>> MyRegistrationsAsync(DateRangeRequest request, CancellationToken ct)
    {
        CheckRange(request.From, request.To);
        Guid me = Me();
        return await Map(db.ShiftRegistrationEntities.AsNoTracking().Where(x => !x.IsDeleted && x.EmployeeId == me && x.WorkDate >= request.From && x.WorkDate <= request.To)).ToListAsync(ct);
    }

    public async Task<List<ShiftOptionDto>> ShiftsAsync(CancellationToken ct)
    {
        Guid me = Me();
        Guid? company = await db.EmployeeEntities.Where(x => x.Id == me).Select(x => x.CompanyId).FirstOrDefaultAsync(ct);
        return await db.ShiftMasterEntities.AsNoTracking().Where(x => !x.IsDeleted && x.IsActive && (x.CompanyId == null || x.CompanyId == company)).OrderBy(x => x.StartTime)
            .Select(x => new ShiftOptionDto(x.Id, x.Name, x.StartTime, x.EndTime)).ToListAsync(ct);
    }

    public async Task<int> RegisterAsync(RegisterShiftRequest request, CancellationToken ct)
    {
        Guid me = Me();
        List<DateOnly> dates = [.. request.Dates.Distinct().Order()];
        if (dates.Count is 0 or > MaxDays)
        {
            throw new BusinessException("Vui lòng chọn từ 1 đến 31 ngày.");
        }

        if (dates[0] <= BusinessDateHelper.Today() || dates[^1] > BusinessDateHelper.Today().AddDays(90))
        {
            throw new BusinessException("Chỉ đăng ký ca từ ngày mai đến 90 ngày tới.");
        }

        if (!(await ShiftsAsync(ct)).Any(x => x.Id == request.ShiftMasterId))
        {
            throw new BusinessException("Ca này không dùng được.");
        }

        DateOnly? scheduled = await db.WorkScheduledEmployeeEntities.Where(x => !x.IsDeleted && x.EmployeeId == me && dates.Contains(x.WorkDate)).Select(x => (DateOnly?)x.WorkDate).FirstOrDefaultAsync(ct);
        if (scheduled is { } busy)
        {
            throw new BusinessException($"Ngày {busy:dd/MM/yyyy} bạn đã có lịch ca. Muốn đổi thì tạo đơn đổi ca.");
        }

        HashSet<DateOnly> existing = [.. await db.ShiftRegistrationEntities.Where(x => !x.IsDeleted && x.EmployeeId == me && x.ShiftMasterId == request.ShiftMasterId && dates.Contains(x.WorkDate)).Select(x => x.WorkDate).ToListAsync(ct)];
        List<DateOnly> added = [.. dates.Where(x => !existing.Contains(x))];
        db.ShiftRegistrationEntities.AddRange(added.Select(x => new ShiftRegistrationEntity
        {
            EmployeeId = me,
            WorkDate = x,
            ShiftMasterId = request.ShiftMasterId,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            CreatedBy = currentUser.UserId ?? Guid.Empty,
        }));
        await db.SaveChangesAsync(ct);
        return added.Count;
    }

    public async Task CancelRegistrationAsync(Guid id, CancellationToken ct)
    {
        Guid me = Me();
        ShiftRegistrationEntity entity = await db.ShiftRegistrationEntities.FirstOrDefaultAsync(x => x.Id == id && x.EmployeeId == me && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy đăng ký.");
        if (entity.Status != ShiftRegistrationStatus.Pending)
        {
            throw new BusinessException("Ca này đã được xếp, bạn cần tạo đơn đổi ca.");
        }

        entity.IsDeleted = true;
        entity.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<MyShiftDto>> MyScheduleAsync(DateRangeRequest request, CancellationToken ct)
    {
        CheckRange(request.From, request.To);
        Guid me = Me();
        ShiftCalendar calendar = await ShiftCalendar.LoadAsync(db, [me], request.From, request.To, ct);
        List<MyShiftDto> result = [];
        for (DateOnly day = request.From; day <= request.To; day = day.AddDays(1))
        {
            if (calendar.Get(me, day) is { } slot)
            {
                result.Add(new MyShiftDto(day, slot.ShiftMasterId, slot.Name, slot.Start, slot.End));
            }
        }

        return result;
    }

    private async Task<HashSet<(Guid, DateOnly)>> LeavesAsync(List<Guid> ids, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var leaves = await db.RegisterDayOffEntities.AsNoTracking().Where(x => !x.IsDeleted && x.Status == DayOffStatus.APPROVED && ids.Contains(x.EmployeeId) && x.FromDate <= to && x.ToDate >= from)
            .Select(x => new { x.EmployeeId, x.FromDate, x.ToDate }).ToListAsync(ct);
        HashSet<(Guid, DateOnly)> result = [];
        foreach (var leave in leaves)
        {
            for (DateOnly day = leave.FromDate < from ? from : leave.FromDate; day <= leave.ToDate && day <= to; day = day.AddDays(1))
            {
                result.Add((leave.EmployeeId, day));
            }
        }

        return result;
    }

    private static IQueryable<ShiftRegistrationDto> Map(IQueryable<ShiftRegistrationEntity> query)
        => query.OrderBy(x => x.WorkDate).ThenBy(x => x.ShiftMaster!.StartTime).ThenBy(x => x.Employee!.Code).Select(x => new ShiftRegistrationDto(
            x.Id, x.WorkDate, x.ShiftMasterId, x.ShiftMaster!.Name, x.ShiftMaster.StartTime, x.ShiftMaster.EndTime, x.Status, x.Note, x.Employee!.Code, x.Employee.FullName));

    private static bool Works(EmployeeEntity x, DateOnly day)
        => DateOnly.FromDateTime(x.JoinDate) <= day && (x.ResignationDate is null || DateOnly.FromDateTime(x.ResignationDate.Value) >= day);

    private static void CheckRange(DateOnly from, DateOnly to)
    {
        if (from == default || to < from || to.DayNumber - from.DayNumber >= MaxDays)
        {
            throw new BusinessException("Khoảng ngày không đúng, tối đa 31 ngày.");
        }
    }

    private Guid Me() => currentUser.EmployeeId is { } id && id != Guid.Empty ? id : throw new BusinessException("Tài khoản chưa gắn với hồ sơ nhân viên.");

    private static int MondayIndex(DayOfWeek day) => ((int)day + 6) % 7;

    private static DateOnly Monday(DateOnly day) => day.AddDays(-MondayIndex(day.DayOfWeek));
}
