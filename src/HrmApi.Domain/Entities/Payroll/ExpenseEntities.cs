using HrmApi.Domain.Common;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Enums;

namespace HrmApi.Domain.Entities.Payroll;

/// <summary>Đề nghị thanh toán: công tác phí hoặc khoản nhân viên đã chi thay công ty.</summary>
public class ExpenseClaimEntity : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public Guid EmployeeId { get; set; }
    public string Title { get; set; } = string.Empty;

    /// <summary>Là chuyến công tác, khi đó có nơi đến và ngày đi, ngày về.</summary>
    public bool IsTrip { get; set; }
    public string? Destination { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal? ApprovedAmount { get; set; }
    public string Status { get; set; } = ExpenseClaimStatus.Draft;

    /// <summary>Trả cùng kỳ lương; không thì kế toán chi riêng.</summary>
    public bool PayWithSalary { get; set; } = true;
    public int? PayYear { get; set; }
    public int? PayMonth { get; set; }
    public DateTime? PaidAt { get; set; }
    public Guid? ApproverId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }

    public virtual EmployeeEntity? Employee { get; set; }
    public virtual ICollection<ExpenseItemEntity> Items { get; set; } = [];
}

public class ExpenseItemEntity : BaseEntity
{
    public Guid ClaimId { get; set; }
    public string Category { get; set; } = ExpenseCategory.Other;
    public DateOnly SpentOn { get; set; }
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public string? InvoiceNumber { get; set; }

    /// <summary>Ảnh hoặc file hóa đơn.</summary>
    public string? InvoiceUrl { get; set; }
    public int Order { get; set; }

    public virtual ExpenseClaimEntity? Claim { get; set; }
}

/// <summary>Định mức một ngày cho một loại chi. Vượt định mức vẫn gửi được, người duyệt sẽ thấy cảnh báo.</summary>
public class ExpenseLimitEntity : BaseEntity
{
    public string Category { get; set; } = string.Empty;
    public Guid? PositionMasterId { get; set; }
    public decimal MaxPerDay { get; set; }

    public virtual Organization.PositionMasterEntity? PositionMaster { get; set; }
}
