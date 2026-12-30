using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Notification;
using HrmApi.Domain.Entities.Settings;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmApi.Infrastructure.Services.Messaging;

/// <summary>Từ thông báo trong ứng dụng, xếp thêm email, SMS, Zalo (theo mẫu đang bật) và thông báo đẩy vào hàng đợi.</summary>
public sealed class NotificationFanout(IApplicationDbContext context, ILogger<NotificationFanout> logger)
{
    public async Task EnqueueAsync(IReadOnlyCollection<NotificationEntity> notifications, CancellationToken ct)
    {
        try
        {
            var messages = await BuildAsync(notifications, ct);
            if (messages.Count > 0)
            {
                context.OutboxMessageEntities.AddRange(messages);
                await context.SaveChangesAsync(ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Thông báo trong ứng dụng đã lưu; lỗi ở kênh phụ không được làm hỏng nghiệp vụ
            logger.LogError(ex, "Không xếp được tin gửi ra ngoài.");
        }
    }

    private async Task<List<OutboxMessageEntity>> BuildAsync(IReadOnlyCollection<NotificationEntity> notifications, CancellationToken ct)
    {
        var types = notifications.Select(x => x.Type).Distinct().ToList();
        var templates = await context.NotificationTemplateEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && x.IsActive && types.Contains(x.Code))
            .ToListAsync(ct);

        // UserId của thông báo có thể là mã nhân viên khi nhân viên chưa có tài khoản
        var ids = notifications.Select(x => x.UserId).Concat(notifications.Select(x => x.EmployeeId ?? Guid.Empty)).Distinct().ToList();
        var devices = await context.DeviceTokenEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && x.IsActive && ids.Contains(x.UserId) && x.Token.StartsWith("ExponentPushToken"))
            .Select(x => new { x.UserId, x.Token })
            .ToListAsync(ct);
        if (templates.Count == 0 && devices.Count == 0)
        {
            return [];
        }

        var settings = await context.NotificationSettingEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && ids.Contains(x.UserId))
            .ToDictionaryAsync(x => x.UserId, ct);
        var employees = await context.EmployeeEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && (ids.Contains(x.Id) || (x.UserId != null && ids.Contains(x.UserId.Value))))
            .Select(x => new { x.Id, x.UserId, x.Code, x.LastName, x.FirstName, x.CompanyEmail, x.Email, x.Phone })
            .ToListAsync(ct);
        var users = await context.UserEntities.AsNoTracking()
            .Where(x => !x.IsDeleted && ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => new { x.Username, x.Email, x.PhoneNumber }, ct);

        List<OutboxMessageEntity> messages = [];
        foreach (var notification in notifications)
        {
            settings.TryGetValue(notification.UserId, out var setting);
            if (setting != null && !IsTypeEnabled(setting, notification.Type))
            {
                continue;
            }

            if (setting?.PushEnabled != false)
            {
                messages.AddRange(devices.Where(x => x.UserId == notification.UserId).Select(x => x.Token).Distinct().Select(token =>
                    Create(notification, OutboxChannel.Push, token, notification.Title, notification.Content)));
            }

            var employee = employees.FirstOrDefault(x => x.Id == notification.EmployeeId)
                ?? employees.FirstOrDefault(x => x.UserId == notification.UserId || x.Id == notification.UserId);
            var user = users.GetValueOrDefault(notification.UserId);
            var emailAddress = First(employee?.CompanyEmail, user?.Email, employee?.Email);
            var phone = PhoneHelper.ToInternational(First(employee?.Phone, user?.PhoneNumber));
            Dictionary<string, string> values = new()
            {
                ["title"] = notification.Title,
                ["content"] = notification.Content,
                ["employeeName"] = employee != null ? $"{employee.LastName} {employee.FirstName}".Trim() : user?.Username ?? string.Empty,
                ["employeeCode"] = employee?.Code ?? string.Empty,
                ["date"] = BusinessDateHelper.Today().ToString("dd/MM/yyyy"),
            };
            foreach (var template in templates.Where(x => x.Code == notification.Type))
            {
                if (Render(notification, template, values, setting?.EmailEnabled == false ? null : emailAddress, phone) is { } message)
                {
                    messages.Add(message);
                }
            }
        }

        return messages;
    }

    private static OutboxMessageEntity? Render(
        NotificationEntity notification, NotificationTemplateEntity template, Dictionary<string, string> values, string? emailAddress, string? phone)
    {
        switch (template.Channel)
        {
            case NotificationChannel.Email when emailAddress != null:
                var subject = NotificationTemplateRenderer.Render(template.Subject ?? "{{title}}", values).ReplaceLineEndings(" ");
                var email = Create(notification, OutboxChannel.Email, emailAddress, subject, NotificationTemplateRenderer.Render(template.Body, values, html: true));
                email.PayslipSalaryId = notification is { Type: NotificationType.Payslip, TargetType: "SALARY" } ? notification.TargetId : null;
                return email;
            case NotificationChannel.Sms when phone != null:
                return Create(notification, OutboxChannel.Sms, phone, null, NotificationTemplateRenderer.Render(template.Body, values));
            case NotificationChannel.Zalo when phone != null:
                var message = Create(notification, OutboxChannel.Zalo, phone, null, NotificationTemplateRenderer.RenderZalo(template.Body, values));
                message.ExternalTemplateId = template.ExternalTemplateId;
                return message;
            default:
                return null;
        }
    }

    private static OutboxMessageEntity Create(NotificationEntity notification, string channel, string recipient, string? subject, string body) => new()
    {
        Channel = channel,
        Recipient = recipient,
        Subject = subject?.Length > 500 ? subject[..500] : subject,
        Body = body,
        EventType = notification.Type,
    };

    private static bool IsTypeEnabled(NotificationSettingEntity setting, string type) => type switch
    {
        NotificationType.Leave => setting.NotifyOnLeave,
        NotificationType.Overtime => setting.NotifyOnOvertime,
        NotificationType.Attendance => setting.NotifyOnAttendance,
        NotificationType.Payslip => setting.NotifyOnPayslip,
        NotificationType.Contract => setting.NotifyOnContract,
        NotificationType.Recruitment => setting.NotifyOnRecruitment,
        _ => true,
    };

    private static string? First(params string?[] values) => values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
}
