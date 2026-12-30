using HrmApi.Application.DTOs.Workflow;

namespace HrmApi.Application.Common.Interfaces
{
    public interface IWorkflowEngine
    {

        Task<Guid?> StartAsync(
            string entityType,
            Guid entityId,
            Guid? companyId = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Ghi quyết định ở bước hiện tại, có kiểm tra người duyệt. Trả true khi đơn đã đủ bước, bị từ chối hoặc không có quy trình:
        /// nơi gọi áp dụng kết quả và lưu. Trả false khi còn bước sau: đã lưu và báo người duyệt tiếp theo, đơn giữ trạng thái chờ.
        /// </summary>
        Task<bool> DecideAsync(
            string entityType,
            Guid entityId,
            bool approve,
            string? note,
            CancellationToken cancellationToken = default);

        /// <summary>Dừng quy trình khi đơn bị hủy. Chưa lưu, nơi gọi lưu cùng đơn.</summary>
        Task CancelAsync(string entityType, Guid entityId, CancellationToken cancellationToken = default);

        Task<List<WorkflowInboxItemDto>> GetInboxAsync(
            Guid employeeId,
            CancellationToken cancellationToken = default);
    }
}
