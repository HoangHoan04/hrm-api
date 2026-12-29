using System.Text.Json;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Notification;
using HrmApi.Domain.Entities.Settings;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmApi.Application.Common.Services
{
    public class WebhookDeliveryService : IWebhookDeliveryService
    {
        private readonly IApplicationDbContext _context;
        private readonly ILogger<WebhookDeliveryService> _logger;

        public WebhookDeliveryService(IApplicationDbContext context, ILogger<WebhookDeliveryService> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task PublishAsync(string eventType, object payload, CancellationToken cancellationToken = default)
        {
            try
            {
                List<WebhookSubscriptionEntity> subscriptions = await _context.WebhookSubscriptionEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.IsActive)
                    .ToListAsync(cancellationToken);
                List<OutboxMessageEntity> messages = [.. subscriptions
                    .Where(x => MatchesEvent(x.EventTypes, eventType))
                    .Select(x => BuildMessage(x, eventType, payload))];
                if (messages.Count > 0)
                {
                    _context.OutboxMessageEntities.AddRange(messages);
                    _ = await _context.SaveChangesAsync(cancellationToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Không xếp được sự kiện webhook {EventType}", eventType);
            }
        }

        internal static OutboxMessageEntity BuildMessage(WebhookSubscriptionEntity subscription, string eventType, object payload)
        {
            return new()
            {
                Channel = OutboxChannel.Webhook,
                Recipient = subscription.Url,
                EventType = eventType,
                WebhookSubscriptionId = subscription.Id,
                Body = JsonSerializer.Serialize(new { eventType, occurredAt = DateTime.UtcNow, data = payload }, JsonSerializerOptions.Web),
            };
        }

        private static bool MatchesEvent(string eventTypes, string eventType)
        {
            return eventTypes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(x => x == "*" || x.Equals("ALL", StringComparison.OrdinalIgnoreCase) || x.Equals(eventType, StringComparison.OrdinalIgnoreCase));
        }
    }
}
