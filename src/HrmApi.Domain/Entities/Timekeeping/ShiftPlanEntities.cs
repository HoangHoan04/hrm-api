using HrmApi.Domain.Common;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Organization;
using HrmApi.Domain.Enums;

namespace HrmApi.Domain.Entities.Timekeeping;

/// <summary>Số người cần cho một ca vào một thứ trong tuần, theo chi nhánh hoặc phòng ban.</summary>
public class ShiftDemandEntity : BaseEntity
{
    public Guid ShiftMasterId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? DepartmentId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public int Required { get; set; }

    public virtual ShiftMasterEntity? ShiftMaster { get; set; }
    public virtual BranchEntity? Branch { get; set; }
    public virtual DepartmentEntity? Department { get; set; }
}

/// <summary>Nhân viên đăng ký ca muốn làm. Xếp ca tự động ưu tiên người đã đăng ký.</summary>
public class ShiftRegistrationEntity : BaseEntity
{
    public Guid EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
    public Guid ShiftMasterId { get; set; }
    public string Status { get; set; } = ShiftRegistrationStatus.Pending;
    public string? Note { get; set; }

    public virtual EmployeeEntity? Employee { get; set; }
    public virtual ShiftMasterEntity? ShiftMaster { get; set; }
}

/// <summary>Đơn đổi ca. Người được nhờ đồng ý trước, sau đó quản lý duyệt.</summary>
public class ShiftSwapEntity : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public Guid EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
    public Guid PeerEmployeeId { get; set; }

    /// <summary>Ngày của người kia mà người xin đổi nhận lại; trống là nhờ làm thay, trùng <see cref="WorkDate"/> là đổi ca trong cùng ngày.</summary>
    public DateOnly? PeerWorkDate { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = ShiftSwapStatus.WaitingPeer;
    public Guid? ApproverId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }

    public virtual EmployeeEntity? Employee { get; set; }
    public virtual EmployeeEntity? PeerEmployee { get; set; }
}

/// <summary>Nhật ký từng lượt chấm công, để đối chiếu khi có nghi vấn.</summary>
public class PunchLogEntity : BaseEntity
{
    public Guid EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
    public DateTime At { get; set; }
    public bool IsCheckIn { get; set; }
    public string Source { get; set; } = PunchSource.Mobile;
    public string? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? AccuracyMeters { get; set; }
    public bool IsMocked { get; set; }
}

/// <summary>Lượt chấm công có dấu hiệu gian lận, chờ nhân sự xem.</summary>
public class PunchAlertEntity : BaseEntity
{
    public Guid EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string Status { get; set; } = PunchAlertStatus.New;
    public Guid? ReviewedByEmployeeId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }

    public virtual EmployeeEntity? Employee { get; set; }
}
