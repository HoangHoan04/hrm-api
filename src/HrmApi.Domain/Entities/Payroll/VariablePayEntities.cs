using HrmApi.Domain.Common;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Enums;

namespace HrmApi.Domain.Entities.Payroll;

/// <summary>Khoản lương do công ty tự khai công thức. Mã trùng một khoản có sẵn (BASIC, OVERTIME, mã phụ cấp...) thì thay khoản đó.</summary>
public class SalaryFormulaEntity : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string ItemType { get; set; } = SalaryItemType.Income;
    public string Expression { get; set; } = string.Empty;
    public bool IsTaxable { get; set; } = true;

    /// <summary>Chỉ áp dụng cho một công ty; trống là mọi công ty.</summary>
    public Guid? CompanyId { get; set; }

    /// <summary>Chỉ áp dụng cho một cấu hình lương; trống là mọi cấu hình.</summary>
    public Guid? SalaryConfigId { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual SalaryConfigEntity? SalaryConfig { get; set; }
}

/// <summary>Đơn giá một sản phẩm hoặc công đoạn.</summary>
public class PieceRateEntity : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal UnitPrice { get; set; }
    public Guid? CompanyId { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Sản lượng một nhân viên làm trong ngày. Đơn giá được chép lại lúc ghi, đổi đơn giá sau đó không làm sai số cũ.</summary>
public class PieceWorkEntity : BaseEntity
{
    public Guid EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
    public Guid PieceRateId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }

    public virtual EmployeeEntity? Employee { get; set; }
    public virtual PieceRateEntity? PieceRate { get; set; }
}

/// <summary>Hoa hồng của nhân viên trong kỳ, nhận từ CRM hoặc nhập tay.</summary>
public class CommissionEntity : BaseEntity
{
    public Guid EmployeeId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }

    /// <summary>Nơi gửi: CRM, MANUAL hoặc tên hệ thống khác. Gửi lại cả kỳ thì thay phần cũ của đúng nơi đó.</summary>
    public string Source { get; set; } = string.Empty;
    public string? Reference { get; set; }

    /// <summary>Doanh số dùng để tính hoa hồng.</summary>
    public decimal BaseAmount { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }

    public virtual EmployeeEntity? Employee { get; set; }
}
