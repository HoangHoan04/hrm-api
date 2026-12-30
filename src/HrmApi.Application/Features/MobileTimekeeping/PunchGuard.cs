using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.Common.Services;
using HrmApi.Application.DTOs.Timekeeping;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.MobileTimekeeping;

public sealed class PunchAlertPageQuery : PagedRequest
{
    public string? Status { get; set; }
    public string? Kind { get; set; }
    public Guid? EmployeeId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

public sealed record PunchAlertDto(
    Guid Id, Guid EmployeeId, string EmployeeCode, string? EmployeeName, DateOnly WorkDate, string Kind, string Detail, string Status, DateTime? CreatedAt, DateTime? ReviewedAt, string? ReviewNote);

public sealed class ReviewPunchAlertRequest
{
    public Guid Id { get; set; }

    /// <summary>Đúng là gian lận; ngược lại là bỏ qua.</summary>
    public bool Confirmed { get; set; }
    public string? Note { get; set; }
}

public sealed record PunchLogDto(Guid Id, DateTime At, bool IsCheckIn, string Source, string? DeviceName, double? Latitude, double? Longitude, double? AccuracyMeters, bool IsMocked);

public sealed class PunchLogRequest
{
    public Guid EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
}

/// <summary>Ghi nhật ký lượt chấm công và tìm dấu hiệu gian lận. Chỉ vị trí giả mới bị từ chối, còn lại để nhân sự xem.</summary>
public sealed class PunchGuard(IApplicationDbContext db, ICurrentUserService currentUser, IDataScopeService dataScope, INotificationService notifications)
{
    private const double MaxSpeedKmh = 150, MinTravelMeters = 2000;
    private const int RepeatedPunches = 5;

    /// <summary>Chưa lưu, trừ khi lượt bị từ chối.</summary>
    public async Task CheckAsync(EmployeeEntity employee, DateOnly workDate, DateTime at, bool isCheckIn, MobilePunchRequest punch, bool blockMocked, CancellationToken ct)
    {
        string? deviceId = Cut(punch.DeviceId, 100);
        PunchLogEntity log = new()
        {
            EmployeeId = employee.Id,
            WorkDate = workDate,
            At = at,
            IsCheckIn = isCheckIn,
            Source = PunchSource.Mobile,
            DeviceId = deviceId,
            DeviceName = Cut(punch.DeviceName, 200),
            Latitude = punch.Latitude,
            Longitude = punch.Longitude,
            AccuracyMeters = punch.AccuracyMeters,
            IsMocked = punch.IsMocked,
            CreatedBy = currentUser.UserId ?? Guid.Empty,
        };

        if (punch.IsMocked)
        {
            await AlertAsync(employee, workDate, PunchAlertKind.MockedLocation, $"Điện thoại {log.DeviceName ?? "không rõ tên"} báo vị trí do ứng dụng giả lập đưa ra, lúc {Local(at)}.", ct);
            if (blockMocked)
            {
                await db.SaveChangesAsync(ct);
                throw new BusinessException("Điện thoại đang dùng vị trí giả lập. Hãy tắt ứng dụng giả vị trí rồi chấm công lại.");
            }
        }

        if (deviceId is not null)
        {
            List<string> others = await db.PunchLogEntities.AsNoTracking().Where(x => !x.IsDeleted && x.DeviceId == deviceId && x.WorkDate == workDate && x.EmployeeId != employee.Id)
                .Join(db.EmployeeEntities, x => x.EmployeeId, x => x.Id, (_, x) => x.Code + " " + x.FullName).Distinct().Take(5).ToListAsync(ct);
            if (others.Count > 0)
            {
                await AlertAsync(employee, workDate, PunchAlertKind.SharedDevice, $"Cùng một điện thoại ({log.DeviceName ?? "không rõ tên"}) đã chấm công trong ngày cho {string.Join(", ", others)}.", ct);
            }
        }

        List<PunchLogEntity> recent = await db.PunchLogEntities.AsNoTracking().Where(x => !x.IsDeleted && x.EmployeeId == employee.Id && x.At < at && !x.IsMocked && x.Latitude != null && x.Longitude != null)
            .OrderByDescending(x => x.At).Take(RepeatedPunches).ToListAsync(ct);
        if (!punch.IsMocked && recent.FirstOrDefault() is { } last && at - last.At < TimeSpan.FromHours(24))
        {
            double meters = GeoHelper.HaversineDistanceMeters(last.Latitude!.Value, last.Longitude!.Value, punch.Latitude, punch.Longitude) - (last.AccuracyMeters ?? 0) - (punch.AccuracyMeters ?? 0);
            double hours = Math.Max((at - last.At).TotalHours, 1.0 / 60);
            if (meters > MinTravelMeters && meters / 1000 / hours > MaxSpeedKmh)
            {
                await AlertAsync(employee, workDate, PunchAlertKind.ImpossibleTravel, $"Cách lượt chấm lúc {Local(last.At)} {meters / 1000:0.#} km mà chỉ sau {hours * 60:0} phút.", ct);
            }
        }

        // Định vị thật luôn xê dịch vài mét, trùng tuyệt đối nhiều ngày liền là tọa độ cố định
        if (!punch.IsMocked && recent.Count == RepeatedPunches && recent.Select(x => x.WorkDate).Distinct().Count() >= 3 && recent.All(x => x.Latitude == punch.Latitude && x.Longitude == punch.Longitude))
        {
            await AlertAsync(employee, workDate, PunchAlertKind.RepeatedCoordinates, $"{RepeatedPunches + 1} lượt chấm gần nhất có tọa độ giống hệt nhau ({punch.Latitude}, {punch.Longitude}).", ct);
        }

        db.PunchLogEntities.Add(log);
    }

    public async Task<PagedResult<PunchAlertDto>> PageAsync(PunchAlertPageQuery request, CancellationToken ct)
    {
        IQueryable<PunchAlertEntity> query = await db.PunchAlertEntities.AsNoTracking().Where(x => !x.IsDeleted
                && (request.Status == null || request.Status == "" || x.Status == request.Status) && (request.Kind == null || request.Kind == "" || x.Kind == request.Kind)
                && (request.EmployeeId == null || x.EmployeeId == request.EmployeeId) && (request.From == null || x.WorkDate >= request.From) && (request.To == null || x.WorkDate <= request.To))
            .ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.OperatePunchAlertView, ct);
        int total = await query.CountAsync(ct);
        List<PunchAlertDto> rows = await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((request.PageIndex - 1) * request.PageSize).Take(request.PageSize)
            .Select(x => new PunchAlertDto(x.Id, x.EmployeeId, x.Employee!.Code, x.Employee.FullName, x.WorkDate, x.Kind, x.Detail, x.Status, x.CreatedAt, x.ReviewedAt, x.ReviewNote)).ToListAsync(ct);
        return new PagedResult<PunchAlertDto>(rows, total, request.PageIndex, request.PageSize);
    }

    public async Task<List<PunchLogDto>> LogsAsync(PunchLogRequest request, CancellationToken ct)
        => await db.CanViewEmployeeAsync(request.EmployeeId, dataScope, PermissionCodes.OperatePunchAlertView, ct)
            ? await db.PunchLogEntities.AsNoTracking().Where(x => !x.IsDeleted && x.EmployeeId == request.EmployeeId && x.WorkDate == request.WorkDate).OrderBy(x => x.At)
                .Select(x => new PunchLogDto(x.Id, x.At, x.IsCheckIn, x.Source, x.DeviceName, x.Latitude, x.Longitude, x.AccuracyMeters, x.IsMocked)).ToListAsync(ct)
            : throw AppException.Forbidden("Nhân viên này không thuộc phạm vi bạn được xem.");

    public async Task ReviewAsync(ReviewPunchAlertRequest request, CancellationToken ct)
    {
        PunchAlertEntity entity = await (await db.PunchAlertEntities.Where(x => x.Id == request.Id && !x.IsDeleted)
            .ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.OperatePunchAlertReview, ct)).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Không tìm thấy cảnh báo.");
        if (entity.EmployeeId == currentUser.EmployeeId && !currentUser.IsAdmin)
        {
            throw AppException.Forbidden("Bạn không tự xử lý cảnh báo của mình được.");
        }

        (entity.Status, entity.ReviewNote) = (request.Confirmed ? PunchAlertStatus.Confirmed : PunchAlertStatus.Dismissed, Cut(request.Note, 500));
        (entity.ReviewedAt, entity.ReviewedByEmployeeId, entity.UpdatedAt, entity.UpdatedBy) = (DateTime.UtcNow, currentUser.EmployeeId, DateTime.UtcNow, currentUser.UserId);
        await db.SaveChangesAsync(ct);
    }

    private async Task AlertAsync(EmployeeEntity employee, DateOnly workDate, string kind, string detail, CancellationToken ct)
    {
        if (await db.PunchAlertEntities.AnyAsync(x => !x.IsDeleted && x.EmployeeId == employee.Id && x.WorkDate == workDate && x.Kind == kind, ct))
        {
            return;
        }

        PunchAlertEntity alert = new() { EmployeeId = employee.Id, WorkDate = workDate, Kind = kind, Detail = detail, CreatedBy = currentUser.UserId ?? Guid.Empty };
        db.PunchAlertEntities.Add(alert);
        await notifications.NotifyAdminsAsync("Chấm công có dấu hiệu bất thường", $"{employee.FullName ?? employee.Code}, ngày {workDate:dd/MM/yyyy}. {detail}", NotificationType.Attendance, NotificationSeverity.Warning,
            "/operate-manager/time-attendance/punch-alert", "PUNCH_ALERT", alert.Id, employee.CompanyId, null, ct);
    }

    private static string Local(DateTime at) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), BusinessDateHelper.TimeZone).ToString("HH:mm dd/MM");

    private static string? Cut(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : value.Trim() is { } text && text.Length > max ? text[..max] : value.Trim();
}
