using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Notification;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmApi.Application.Features.Core;

/// <summary>Phân hệ khác mà người đang dùng vào được, để chuyển nhanh.</summary>
public sealed record CoreApp(string Code, string Name, string? Icon, string? Color, string? Url);

/// <summary>Khai báo HRM với Core, chuyển thông báo sang hộp thư chung, đọc danh sách phân hệ.</summary>
public sealed class CoreLinkService(IApplicationDbContext db, ICurrentUserService currentUser, ICoreClient core, CoreOptions options, ILogger<CoreLinkService> logger)
{
    public const string Version = "2.0.0";
    private const string ApprovalEvent = "hrm.approval.waiting";
    private const int MaxRecipients = 200;

    /// <summary>Thông báo cũ hơn thế này thì không gửi nữa, để lúc mới nối không dội cả loạt việc cũ.</summary>
    private static readonly TimeSpan NotifyWindow = TimeSpan.FromDays(1);

    private static readonly string[] ApprovalTargets = ["LEAVE_REQUEST", "OVERTIME_REQUEST", "WORKFLOW"];

    private static readonly Dictionary<string, (string Event, string Name)> Events = new()
    {
        [NotificationType.Leave] = ("hrm.leave.updated", "Kết quả đơn nghỉ phép"),
        [NotificationType.Overtime] = ("hrm.overtime.updated", "Kết quả đơn tăng ca"),
        [NotificationType.Attendance] = ("hrm.attendance.reminder", "Nhắc chấm công"),
        [NotificationType.Payslip] = ("hrm.payslip.ready", "Có phiếu lương"),
        [NotificationType.Contract] = ("hrm.contract.expiring", "Hợp đồng lao động"),
        [NotificationType.Recruitment] = ("hrm.recruitment.updated", "Tuyển dụng"),
        [NotificationType.Performance] = ("hrm.performance.updated", "Đánh giá hiệu suất"),
        [NotificationType.Announcement] = ("hrm.announcement", "Thông báo công ty"),
        [NotificationType.System] = ("hrm.system", "Việc nhân sự khác"),
    };

    public async Task DeclareAsync(CancellationToken ct)
    {
        var roles = await db.RoleEntities.AsNoTracking().Where(r => !r.IsDeleted && r.IsActive).OrderBy(r => r.Code).Select(r => new { code = r.Code, name = r.Name }).ToListAsync(ct);
        // HRM đã tự gửi email, SMS, Zalo và thông báo đẩy; qua Core chỉ vào hộp thư chung để người dùng không nhận hai lần
        string[] channels = ["IN_APP"];
        _ = await core.SendAsync(HttpMethod.Post, "api/module/declare", new
        {
            version = Version,
            roles = roles.DistinctBy(r => r.code),
            events = Events.Values.Select(e => new { code = e.Event, name = e.Name, channels, priority = "NORMAL" })
                .Prepend(new { code = ApprovalEvent, name = "Đơn chờ duyệt", channels, priority = "NORMAL" }),
            customEntities = new[] { new { code = CustomEntities.Employee, name = "Nhân viên" } },
            printTemplates = Array.Empty<object>(),
        }, ct);
    }

    /// <summary>Chuyển thông báo chưa gửi sang hộp thư chung. Trả về số lần đã gửi.</summary>
    public async Task<int> SendNotificationsAsync(CancellationToken ct)
    {
        DateTime since = DateTime.UtcNow - NotifyWindow;
        var waiting = await (
            from n in db.NotificationEntities
            join u in db.UserEntities on n.UserId equals u.Id
            where !n.IsDeleted && !n.IsRead && n.CoreSentAt == null && n.CreatedAt > since && u.CoreUserId != null && u.IsActive && !u.IsDeleted
            orderby n.CreatedAt
            select new { Notice = n, CoreUserId = u.CoreUserId! }).Take(2000).ToListAsync(ct);
        int sent = 0;
        foreach (var group in waiting.GroupBy(w => (w.Notice.Type, w.Notice.Title, w.Notice.Content, w.Notice.TargetUrl, w.Notice.TargetId)).SelectMany(g => g.Chunk(MaxRecipients)))
        {
            NotificationEntity notice = group[0].Notice;
            (string code, string category) = Classify(notice);
            try
            {
                _ = await core.SendAsync(HttpMethod.Post, "api/module/notify", new
                {
                    @event = code,
                    recipients = group.Select(w => w.CoreUserId).Distinct(),
                    title = notice.Title,
                    body = notice.Content,
                    url = notice.TargetUrl,
                    category,
                    priority = notice.Severity == NotificationSeverity.Danger ? "HIGH" : "NORMAL",
                    entityType = notice.TargetType,
                    entityId = notice.TargetId?.ToString(),
                    idempotencyKey = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(',', group.Select(w => w.Notice.Id).Order())))),
                }, ct);
            }
            catch (CoreUnavailableException e) when (e.Status is >= 400 and < 500 and not (401 or 404 or 429))
            {
                // Core không nhận nội dung này thì gửi lại cũng vậy, bỏ qua để không chặn các thông báo sau
                logger.LogWarning("Core từ chối thông báo {Id}: {Error}", notice.Id, e.Message);
            }

            DateTime now = DateTime.UtcNow;
            foreach (var item in group)
            {
                item.Notice.CoreSentAt = now;
            }

            _ = await db.SaveChangesAsync(ct);
            sent++;
        }

        return sent;
    }

    /// <summary>Trống khi chưa nối Core, tài khoản chưa nối, hoặc Core không trả lời.</summary>
    public async Task<IReadOnlyList<CoreApp>> GetAppsAsync(CancellationToken ct)
    {
        string? coreUserId = options.Enabled ? await db.UserEntities.Where(u => u.Id == currentUser.UserId).Select(u => u.CoreUserId).FirstOrDefaultAsync(ct) : null;
        if (coreUserId == null)
        {
            return [];
        }

        try
        {
            JsonElement json = await core.SendAsync(HttpMethod.Get, $"api/module/users/{Uri.EscapeDataString(coreUserId)}/apps", null, ct);
            return [.. json.GetProperty("items").Deserialize<List<CoreApp>>(JsonSerializerOptions.Web)!
                .Where(a => a.Code != "HRM" && Uri.TryCreate(a.Url, UriKind.Absolute, out Uri? url) && url.Scheme is "http" or "https")];
        }
        catch (CoreUnavailableException e)
        {
            logger.LogWarning("Không đọc được danh sách phân hệ: {Error}", e.Message);
            return [];
        }
    }

    private static (string Event, string Category) Classify(NotificationEntity notice)
    {
        // Đơn mới gửi cho người duyệt có mức INFO; kết quả gửi lại cho người làm đơn là SUCCESS hoặc DANGER
        if (notice.Severity == NotificationSeverity.Info && ApprovalTargets.Contains(notice.TargetType))
        {
            return (ApprovalEvent, "APPROVAL");
        }

        string code = Events.TryGetValue(notice.Type, out var found) ? found.Event : Events[NotificationType.System].Event;
        return (code, notice.Severity == NotificationSeverity.Warning ? "WARNING" : "INFO");
    }
}
