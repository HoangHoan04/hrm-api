using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Settings;
using HrmApi.Domain.Entities.Notification;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Integrations
{
    /// <summary>Nhật ký gửi tin. Không trả nội dung vì có thể chứa dữ liệu cá nhân.</summary>
    public sealed record OutboxMessageDto(
        Guid Id, string Channel, string Recipient, string? Subject, string? EventType, string Status,
        int Attempts, DateTime? NextAttemptAt, DateTime? SentAt, string? LastError, DateTime CreatedAt);

    public class GetOutboxMessagesPagedQuery : SettingsPagedQuery, IRequest<PagedResult<OutboxMessageDto>>
    {
        public string? Channel { get; set; }
        public string? Status { get; set; }
        public Guid? WebhookSubscriptionId { get; set; }
    }

    public class GetOutboxMessagesPagedQueryHandler(IApplicationDbContext context)
        : IRequestHandler<GetOutboxMessagesPagedQuery, PagedResult<OutboxMessageDto>>
    {
        public async Task<PagedResult<OutboxMessageDto>> Handle(GetOutboxMessagesPagedQuery request, CancellationToken cancellationToken)
        {
            IQueryable<OutboxMessageEntity> query = context.OutboxMessageEntities.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(request.Channel))
            {
                query = query.Where(x => x.Channel == request.Channel);
            }

            if (!string.IsNullOrWhiteSpace(request.Status))
            {
                query = query.Where(x => x.Status == request.Status);
            }

            if (request.WebhookSubscriptionId.HasValue)
            {
                query = query.Where(x => x.WebhookSubscriptionId == request.WebhookSubscriptionId);
            }

            if (!string.IsNullOrWhiteSpace(request.Search))
            {
                string s = request.Search.Trim().ToLower();
                query = query.Where(x => x.Recipient.ToLower().Contains(s) || (x.Subject != null && x.Subject.ToLower().Contains(s)));
            }

            int pageIndex = Math.Max(1, request.PageIndex);
            int pageSize = request.PageSize < 1 ? 20 : Math.Min(request.PageSize, 200);
            int total = await query.CountAsync(cancellationToken);
            List<OutboxMessageDto> rows = await query.OrderByDescending(x => x.CreatedAt)
                .Skip((pageIndex - 1) * pageSize).Take(pageSize)
                .Select(x => new OutboxMessageDto(
                    x.Id, x.Channel, x.Channel == OutboxChannel.Push ? "Thiết bị di động" : x.Recipient, x.Subject, x.EventType, x.Status,
                    x.Attempts, x.Status == OutboxStatus.Pending ? x.NextAttemptAt : null, x.SentAt, x.LastError, x.CreatedAt))
                .ToListAsync(cancellationToken);
            return new PagedResult<OutboxMessageDto>(rows, total, pageIndex, pageSize);
        }
    }

    /// <summary>Gửi lại một tin đã hỏng.</summary>
    public class RetryOutboxMessageCommand : SettingsIdRequest, IRequest<bool> { }

    public class RetryOutboxMessageCommandHandler(IApplicationDbContext context) : IRequestHandler<RetryOutboxMessageCommand, bool>
    {
        public async Task<bool> Handle(RetryOutboxMessageCommand request, CancellationToken cancellationToken)
        {
            OutboxMessageEntity? message = await context.OutboxMessageEntities.FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
            if (message == null)
            {
                return false;
            }

            if (message.Status != OutboxStatus.Failed)
            {
                throw new BusinessException("Chỉ gửi lại được tin đã hỏng.");
            }

            message.Status = OutboxStatus.Pending;
            message.Attempts = 0;
            message.NextAttemptAt = DateTime.UtcNow;
            _ = await context.SaveChangesAsync(cancellationToken);
            return true;
        }
    }
}
