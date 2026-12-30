namespace HrmApi.Domain.Entities.Core;

/// <summary>Một lượt đăng nhập qua Core Platform. Chỉ giữ mã băm, trừ hai giá trị phải gửi lại cho Core.</summary>
public class CoreLoginEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string StateHash { get; set; } = string.Empty;

    /// <summary>Mã nằm trong cookie, để vé và mã đăng nhập chỉ dùng được ở đúng trình duyệt đã bắt đầu.</summary>
    public string BrowserHash { get; set; } = string.Empty;
    public string Nonce { get; set; } = string.Empty;
    public string CodeVerifier { get; set; } = string.Empty;
    public string ReturnUrl { get; set; } = "/";
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public string? TicketHash { get; set; }
    public DateTime? TicketExpiresAt { get; set; }
    public Guid? UserId { get; set; }
    public string? CoreSessionId { get; set; }
}

/// <summary>Quyết định duyệt đã nhận từ Core, để Core gửi lại cùng một mã thì không báo lỗi.</summary>
public class CoreDecisionEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string Key { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
