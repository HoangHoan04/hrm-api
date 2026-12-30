using HrmApi.Domain.Common;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Organization;

namespace HrmApi.Domain.Entities.Process
{
    /// <summary>Danh sách việc mẫu cho nhận việc hoặc nghỉ việc. Mẫu theo đúng chức vụ được ưu tiên hơn mẫu chung.</summary>
    public class ProcessTemplateEntity : BaseEntity
    {
        public string Name { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public Guid? CompanyId { get; set; }
        public Guid? PositionMasterId { get; set; }
        public bool IsActive { get; set; } = true;
        public virtual PositionMasterEntity? PositionMaster { get; set; }
        public virtual ICollection<ProcessTemplateItemEntity> Items { get; set; } = [];
    }

    public class ProcessTemplateItemEntity : BaseEntity
    {
        public Guid TemplateId { get; set; }
        public int Order { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }

        /// <summary>EMPLOYEE, MANAGER, HR hoặc PERSON (người chỉ định).</summary>
        public string Assignee { get; set; } = string.Empty;
        public Guid? AssigneeEmployeeId { get; set; }

        /// <summary>Hạn tính từ ngày nhận việc hoặc ngày làm cuối; số âm là trước ngày đó.</summary>
        public int DueOffsetDays { get; set; }
        public virtual ProcessTemplateEntity? Template { get; set; }
    }

    /// <summary>Một lần nhận việc hoặc nghỉ việc của một nhân viên.</summary>
    public class EmployeeProcessEntity : BaseEntity
    {
        public Guid EmployeeId { get; set; }
        public string Kind { get; set; } = string.Empty;

        /// <summary>Ngày nhận việc, hoặc ngày làm việc cuối.</summary>
        public DateOnly AnchorDate { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime? CompletedAt { get; set; }
        public virtual EmployeeEntity? Employee { get; set; }
        public virtual ICollection<EmployeeProcessTaskEntity> Tasks { get; set; } = [];
    }

    public class EmployeeProcessTaskEntity : BaseEntity
    {
        public Guid ProcessId { get; set; }
        public int Order { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Assignee { get; set; } = string.Empty;

        /// <summary>Trống khi việc dành cho bộ phận nhân sự nói chung.</summary>
        public Guid? AssigneeEmployeeId { get; set; }
        public DateOnly DueDate { get; set; }

        /// <summary>NONE, RETURN_ASSETS (phải trả hết tài sản mới xong), LOCK_ACCOUNT (hệ thống tự làm sau ngày cuối).</summary>
        public string Action { get; set; } = string.Empty;
        public DateTime? DoneAt { get; set; }
        public Guid? DoneByUserId { get; set; }
        public string? Note { get; set; }
        public DateOnly? RemindedOn { get; set; }
        public virtual EmployeeProcessEntity? Process { get; set; }
        public virtual EmployeeEntity? AssigneeEmployee { get; set; }
    }
}
