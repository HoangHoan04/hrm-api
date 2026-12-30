using HrmApi.Domain.Common;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Enums;

namespace HrmApi.Domain.Entities.Payroll
{
    /// <summary>Thắc mắc của nhân viên về phiếu lương hoặc về một dòng trong phiếu.</summary>
    public class SalaryInquiryEntity : BaseEntity
    {
        public Guid SalaryId { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid? CompanyId { get; set; }

        /// <summary>Dòng được hỏi, trống là hỏi về cả phiếu.</summary>
        public Guid? LineItemId { get; set; }

        /// <summary>Tên và số tiền của dòng tại lúc hỏi, để còn đối chiếu khi phiếu được tính lại.</summary>
        public string? ItemName { get; set; }
        public decimal? ItemAmount { get; set; }
        public string Status { get; set; } = SalaryInquiryStatus.Open;
        public DateTime LastMessageAt { get; set; } = DateTime.UtcNow;
        public DateTime? ResolvedAt { get; set; }

        public virtual SalaryEntity? Salary { get; set; }
        public virtual EmployeeEntity? Employee { get; set; }
        public virtual ICollection<SalaryInquiryMessageEntity> Messages { get; set; } = [];
    }

    public class SalaryInquiryMessageEntity : BaseEntity
    {
        public Guid InquiryId { get; set; }
        public Guid? SenderUserId { get; set; }
        public string SenderName { get; set; } = string.Empty;

        /// <summary>true khi người gửi là chính nhân viên, false khi là phòng nhân sự.</summary>
        public bool FromEmployee { get; set; }
        public string Content { get; set; } = string.Empty;

        public virtual SalaryInquiryEntity? Inquiry { get; set; }
    }
}
