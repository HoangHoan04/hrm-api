using HrmApi.Domain.Common;

namespace HrmApi.Domain.Entities.Settings
{
    /// <summary>Nhà cung cấp hợp đồng điện tử. HRM gửi file đi ký và nhận kết quả, không tự ký.</summary>
    public class EContractConfigEntity : BaseEntity
    {
        public string Name { get; set; } = string.Empty;
        public string ApiUrl { get; set; } = string.Empty;

        /// <summary>Đã mã hóa.</summary>
        public string ApiKey { get; set; } = string.Empty;

        /// <summary>Đã mã hóa. Dùng kiểm tra chữ ký HMAC của thông báo kết quả.</summary>
        public string WebhookSecret { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }
}
