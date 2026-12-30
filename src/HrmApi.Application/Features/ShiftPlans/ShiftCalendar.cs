using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.ShiftPlans;

/// <param name="ScheduleId">Dòng lịch theo ngày; trống là ca mặc định hằng tuần hoặc giờ của chức vụ.</param>
public sealed record ShiftSlot(Guid? ScheduleId, Guid? ShiftMasterId, Guid? ShiftId, Guid? BranchId, string Name, DateTime Start, DateTime End, int Minutes);

/// <summary>Ca của nhiều người trong một khoảng ngày, đọc một lần. Thứ tự ưu tiên giống lúc chấm công: lịch theo ngày, ca hằng tuần, giờ của chức vụ.</summary>
public sealed class ShiftCalendar
{
    public static readonly TimeSpan MinRest = TimeSpan.FromHours(12);

    private readonly Dictionary<(Guid EmployeeId, DateOnly Date), ShiftSlot?> _changes = [];
    private Dictionary<(Guid EmployeeId, DateOnly Date), WorkScheduledEmployeeEntity> _rows = [];
    private ILookup<Guid, EmployeeWorkPatternEntity> _patterns = null!;
    private Dictionary<Guid, (TimeSpan Start, TimeSpan End)> _positions = [];

    public static async Task<ShiftCalendar> LoadAsync(IApplicationDbContext db, IReadOnlyCollection<Guid> employeeIds, DateOnly from, DateOnly to, CancellationToken ct)
    {
        List<WorkScheduledEmployeeEntity> rows = await db.WorkScheduledEmployeeEntities.AsNoTracking().Include(x => x.ShiftMaster).Include(x => x.Shift!.ShiftMaster)
            .Where(x => !x.IsDeleted && employeeIds.Contains(x.EmployeeId) && x.WorkDate >= from && x.WorkDate <= to).OrderBy(x => x.CreatedAt).ToListAsync(ct);
        List<EmployeeWorkPatternEntity> patterns = await db.EmployeeWorkPatternEntities.AsNoTracking().Include(x => x.ShiftMaster)
            .Where(x => !x.IsDeleted && x.IsActive && x.PatternType == WorkPatternType.FIXED_WEEKLY && employeeIds.Contains(x.EmployeeId)
                && x.EffectiveFrom <= to && (x.EffectiveTo == null || x.EffectiveTo >= from)).ToListAsync(ct);
        var positions = await db.EmployeeEntities.AsNoTracking().Where(x => employeeIds.Contains(x.Id) && x.Position != null && x.Position.PositionMaster != null
                && x.Position.PositionMaster.HourWorkingStart != null && x.Position.PositionMaster.HourWorkingEnd != null)
            .Select(x => new { x.Id, Start = x.Position!.PositionMaster!.HourWorkingStart!.Value, End = x.Position.PositionMaster.HourWorkingEnd!.Value }).ToListAsync(ct);
        return new ShiftCalendar
        {
            _rows = rows.GroupBy(x => (x.EmployeeId, x.WorkDate)).ToDictionary(x => x.Key, x => x.First()),
            _patterns = patterns.ToLookup(x => x.EmployeeId),
            _positions = positions.ToDictionary(x => x.Id, x => (x.Start, x.End)),
        };
    }

    public ShiftSlot? Get(Guid employeeId, DateOnly date)
    {
        if (_changes.TryGetValue((employeeId, date), out ShiftSlot? changed))
        {
            return changed;
        }

        if (_rows.TryGetValue((employeeId, date), out WorkScheduledEmployeeEntity? row))
        {
            return row.Shift is { } shift ? Slot(row.Id, shift.ShiftMaster, shift.Id, row.BranchId ?? shift.BranchId, date, shift.StartTime, shift.EndTime, shift.ShiftMasterId)
                : row.ShiftMaster is { } master ? Of(master, date, row.Id, row.BranchId) : null;
        }

        return Default(employeeId, date);
    }

    /// <summary>Ca khi không có lịch riêng cho ngày đó.</summary>
    public ShiftSlot? Default(Guid employeeId, DateOnly date)
    {
        EmployeeWorkPatternEntity? pattern = Pattern(employeeId, date);
        return pattern is not null ? (WorkPatternHelper.IsWorkDay(pattern, date) && pattern.ShiftMaster is { } master ? Of(master, date, null, pattern.BranchId) : null)
            : _positions.TryGetValue(employeeId, out (TimeSpan Start, TimeSpan End) hours) && date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
                ? Slot(null, null, null, null, date, hours.Start, hours.End, null) : null;
    }

    public bool HasPattern(Guid employeeId, DateOnly date) => Pattern(employeeId, date) is not null;

    public bool HasRow(Guid employeeId, DateOnly date) => _rows.ContainsKey((employeeId, date)) || _changes.ContainsKey((employeeId, date));

    /// <summary>Giả định ca mới để kiểm tra trước khi ghi.</summary>
    public void Set(Guid employeeId, DateOnly date, ShiftSlot? slot) => _changes[(employeeId, date)] = slot;

    /// <summary>Đủ thời gian nghỉ so với ca hôm trước và hôm sau.</summary>
    public bool HasRest(Guid employeeId, DateOnly date, ShiftSlot slot)
        => (Get(employeeId, date.AddDays(-1)) is not { } before || slot.Start - before.End >= MinRest)
            && (Get(employeeId, date.AddDays(1)) is not { } after || after.Start - slot.End >= MinRest);

    public static ShiftSlot Of(ShiftMasterEntity master, DateOnly date, Guid? scheduleId = null, Guid? branchId = null)
        => Slot(scheduleId, master, null, branchId, date, master.StartTime, master.EndTime, master.Id);

    private EmployeeWorkPatternEntity? Pattern(Guid employeeId, DateOnly date)
        => _patterns[employeeId].Where(x => WorkPatternHelper.IsEffectiveOn(x, date)).MaxBy(x => x.EffectiveFrom);

    private static ShiftSlot Slot(Guid? scheduleId, ShiftMasterEntity? master, Guid? shiftId, Guid? branchId, DateOnly date, TimeSpan from, TimeSpan to, Guid? masterId)
    {
        DateTime start = date.ToDateTime(TimeOnly.MinValue) + from, end = date.ToDateTime(TimeOnly.MinValue) + to;
        if (end <= start)
        {
            end = end.AddDays(1);
        }

        return new ShiftSlot(scheduleId, masterId, shiftId, branchId, master?.Name ?? "Giờ hành chính", start, end, Math.Max(0, (int)(end - start).TotalMinutes - (master?.BreakMinutes ?? 0)));
    }
}
