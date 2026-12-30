using System.Security.Cryptography;
using System.Text;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Features.Auth;
using HrmApi.Domain.Entities.Core;
using HrmApi.Domain.Entities.Permission;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Core;

public sealed class CoreTicketRequest
{
    public string? Ticket { get; set; }
    public string? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public string? Platform { get; set; }
}

/// <param name="LogoutUrl">Địa chỉ thoát hẳn khỏi Core.</param>
public sealed record CoreInfoDto(bool Enabled, string? Url, string? LogoutUrl);

/// <summary>Đăng nhập một lần qua Core: OpenID Connect, mã xác thực kèm PKCE. Trình duyệt không cầm token của Core.</summary>
public sealed class CoreLoginService(IApplicationDbContext db, SessionService sessions, ICoreClient core, CoreOptions options)
{
    public static readonly TimeSpan LoginLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(1);

    public CoreInfoDto GetInfo() => options is { Enabled: true, RedirectUri.Length: > 0 }
        ? new CoreInfoDto(true, options.Issuer, $"{options.Issuer}/connect/logout?client_id={Uri.EscapeDataString(options.ClientId!)}"
            + $"&post_logout_redirect_uri={Uri.EscapeDataString($"{Web}/auth/login")}")
        : new CoreInfoDto(false, null, null);

    /// <summary>Địa chỉ trang đăng nhập của Core và mã gắn với trình duyệt.</summary>
    public async Task<(string Url, string Browser)> StartAsync(string? returnUrl, CancellationToken ct)
    {
        if (!GetInfo().Enabled)
        {
            throw AppException.NotFound("Chưa nối với Core Platform.");
        }

        var now = DateTime.UtcNow;
        await db.CoreLoginEntities.Where(l => l.ExpiresAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        var (state, browser, nonce, verifier) = (NewCode(), NewCode(), NewCode(), NewCode());
        db.CoreLoginEntities.Add(new CoreLoginEntity
        {
            StateHash = Hash(state),
            BrowserHash = Hash(browser),
            Nonce = nonce,
            CodeVerifier = verifier,
            ReturnUrl = IsLocal(returnUrl) ? returnUrl! : "/",
            ExpiresAt = now.Add(LoginLifetime),
        });
        await db.SaveChangesAsync(ct);
        var query = new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = options.ClientId!,
            ["redirect_uri"] = options.RedirectUri!,
            ["scope"] = "openid profile email",
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
        };
        return ($"{options.Issuer}/connect/authorize?{string.Join('&', query.Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value)}"))}", browser);
    }

    /// <summary>Xử lý lúc Core trả người dùng về. Luôn trả địa chỉ trang web để chuyển tới, kể cả khi lỗi.</summary>
    public async Task<string> FinishAsync(string? code, string? state, string? error, string? browser, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var (stateHash, browserHash) = (Hash(state ?? ""), Hash(browser ?? ""));

        // Đánh dấu đã dùng trước khi làm tiếp để một mã không chạy được hai lần cùng lúc
        var login = await db.CoreLoginEntities.Where(l => l.StateHash == stateHash && l.BrowserHash == browserHash && l.UsedAt == null && l.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.UsedAt, now), ct) == 1
            ? await db.CoreLoginEntities.SingleAsync(l => l.StateHash == stateHash, ct) : null;
        if (login is null)
        {
            return Failed("Lượt đăng nhập đã hết hạn. Vui lòng thử lại.");
        }

        if (error is not null || string.IsNullOrEmpty(code))
        {
            return Failed(error == "access_denied" ? "Tài khoản Core của bạn chưa được vào phân hệ Nhân sự." : "Core không cho đăng nhập. Vui lòng thử lại.");
        }

        try
        {
            var claims = await core.ExchangeCodeAsync(code, login.CodeVerifier, login.Nonce, ct);
            string? Claim(string type) => claims.FindFirst(type)?.Value;
            var user = await FindUserAsync(Claim("sub"), Claim("email"), string.Equals(Claim("email_verified"), "true", StringComparison.OrdinalIgnoreCase), ct);
            if (user is null)
            {
                return Failed("Tài khoản chưa được cấp quyền vào phân hệ này.");
            }

            if (!user.IsActive)
            {
                return Failed("Tài khoản đã bị khóa. Vui lòng liên hệ quản trị viên.");
            }

            var ticket = NewCode();
            (login.TicketHash, login.TicketExpiresAt, login.UserId, login.CoreSessionId) = (Hash(ticket), now.Add(TicketLifetime), user.Id, Claim("sid"));
            await db.SaveChangesAsync(ct);

            // Đặt sau dấu # để vé không nằm trong nhật ký máy chủ và không lọt sang trang khác
            return $"{Web}/auth/core#ticket={ticket}&returnUrl={Uri.EscapeDataString(login.ReturnUrl)}";
        }
        catch (CoreUnavailableException)
        {
            return Failed("Không đăng nhập được qua Core. Vui lòng thử lại sau.");
        }
    }

    public async Task<AuthResultDto> RedeemAsync(string? ticket, string? browser, DeviceInfo device, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var (ticketHash, browserHash) = (Hash(ticket ?? ""), Hash(browser ?? ""));
        var login = await db.CoreLoginEntities.AsNoTracking().SingleOrDefaultAsync(l => l.TicketHash == ticketHash && l.BrowserHash == browserHash && l.TicketExpiresAt > now, ct);
        if (login?.UserId is not { } userId || await db.CoreLoginEntities.Where(l => l.Id == login.Id && l.TicketExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.TicketExpiresAt, now), ct) == 0)
        {
            throw AppException.Unauthorized("Lượt đăng nhập đã hết hạn. Vui lòng thử lại.");
        }

        var user = await db.UserEntities.Include(u => u.Employee).SingleAsync(u => u.Id == userId, ct);
        AuthUserStore.EnsureCanSignIn(user);
        return await sessions.SignInAsync(user, device, ct, login.CoreSessionId);
    }

    /// <summary>Theo tài khoản đã nối; chưa nối thì theo email đã xác minh, chỉ khi có đúng một tài khoản khớp.</summary>
    private async Task<UserEntity?> FindUserAsync(string? coreUserId, string? email, bool emailVerified, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(coreUserId))
        {
            return null;
        }

        if (await db.UserEntities.SingleOrDefaultAsync(u => u.CoreUserId == coreUserId && !u.IsDeleted, ct) is { } linked)
        {
            return linked;
        }

        if (!emailVerified || string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var lower = email.Trim().ToLowerInvariant();
        var matches = await db.UserEntities.Where(u => !u.IsDeleted
                && (u.Email!.ToLower() == lower || u.Username.ToLower() == lower || u.Employee!.CompanyEmail!.ToLower() == lower)).Take(2).ToListAsync(ct);
        if (matches is not [{ CoreUserId: null } user])
        {
            return null;
        }

        user.CoreUserId = coreUserId;
        await db.SaveChangesAsync(ct);
        return user;
    }

    private string Web => (options.WebUrl ?? "").TrimEnd('/');

    private string Failed(string message) => $"{Web}/auth/core#error={Uri.EscapeDataString(message)}";

    private static bool IsLocal(string? url) => url is { Length: > 0 and <= 500 } && url[0] == '/' && !url.StartsWith("//", StringComparison.Ordinal) && !url.Contains('\\')
        && !url.Any(char.IsControl);

    private static string NewCode() => Base64Url(RandomNumberGenerator.GetBytes(32));

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
