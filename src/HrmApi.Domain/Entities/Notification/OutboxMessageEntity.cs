using HrmApi.Domain.Common;
using HrmApi.Domain.Enums;

namespace HrmApi.Domain.Entities.Notification
{
    /// <summary>
    /// Tin chờ gửi ra ngoài (email, SMS, Zalo, thông báo đẩy, webhook). Tiến trình nền gửi và thử lại khi lỗi.
    /// </summary>
    public class OutboxMessageEntity : BaseEntity
    {
        /// <summary>Giá trị của OutboxChannel.</summary>
        public string Channel { get; set; } = string.Empty;

        /// <summary>Địa chỉ email, số điện thoại, mã thiết bị hoặc URL webhook.</summary>
        public string Recipient { get; set; } = string.Empty;

        public string? Subject { get; set; }
        public string Body { get; set; } = string.Empty;

        /// <summary>Loại thông báo hoặc sự kiện sinh ra tin này.</summary>
        public string? EventType { get; set; }

        /// <summary>Webhook đích, dùng để lấy khóa ký lúc gửi.</summary>
        public Guid? WebhookSubscriptionId { get; set; }

        /// <summary>Mã mẫu tin đã được Zalo duyệt.</summary>
        public string? ExternalTemplateId { get; set; }

        /// <summary>Phiếu lương cần đính kèm dạng PDF. File chỉ được tạo lúc gửi, không lưu trong hàng đợi.</summary>
        public Guid? PayslipSalaryId { get; set; }

        public string Status { get; set; } = OutboxStatus.Pending;
        public int Attempts { get; set; }
        public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
        public DateTime? SentAt { get; set; }
        public string? LastError { get; set; }
    }
}
