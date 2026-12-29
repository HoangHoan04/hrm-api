using HrmApi.Domain.Entities.Settings;

namespace HrmApi.Application.Common.Interfaces
{
    /// <summary>Gửi SMS qua cổng đã cấu hình. Ném MessageSendException khi cổng từ chối.</summary>
    public interface ISmsSender
    {
        /// <returns>Mã tin do nhà cung cấp trả về.</returns>
        Task<string> SendAsync(SmsGatewayConfigEntity config, string phone, string message, CancellationToken cancellationToken = default);
    }

    /// <summary>Gửi tin Zalo ZNS theo mẫu đã được duyệt.</summary>
    public interface IZaloSender
    {
        Task<string> SendAsync(Guid configId, string phone, string templateId, IReadOnlyDictionary<string, string> data, CancellationToken cancellationToken = default);
    }

    /// <summary>Gửi các tin đang chờ trong hàng đợi.</summary>
    public interface IOutboxDispatcher
    {
        /// <returns>Số tin đã xử lý.</returns>
        Task<int> DispatchDueAsync(CancellationToken cancellationToken = default);

        /// <summary>Xóa tin đã gửi hoặc đã bỏ quá 30 ngày.</summary>
        Task<int> PurgeAsync(CancellationToken cancellationToken = default);
    }
}
