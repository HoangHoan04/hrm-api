using System.Security.Cryptography;
using System.Text.Json;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Permission;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Auth;

/// <summary>
/// Đăng nhập bằng Google, Microsoft. Không tự tạo tài khoản: lần đầu khớp theo email đã xác minh, các lần sau theo mã định danh đã liên kết.
/// </summary>
public sealed class SsoService(
    IApplicationDbContext context, AuthUserStore users, SessionService sessions, ISsoIdentityProvider identities, ISecretProtector protector)
{
    private const string StatePurpose = "sso-state";
    private const string TicketPurpose = "sso-2fa";
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(5);

    public SsoStatusDto GetStatus() => new(
        new SsoProviderStatusDto(identities.IsEnabled(SsoProvider.Google)),
        new SsoProviderStatusDto(identities.IsEnabled(SsoProvider.Microsoft)));

    public async Task<SsoStartDto> StartAsync(string provider, CancellationToken ct)
    {
        EnsureEnabled(provider);
        SsoState state = new(StatePurpose, provider, Random(), Random(), DateTime.UtcNow.Add(StateLifetime));
        string token = Seal(state);
        return new SsoStartDto(await identities.BuildAuthorizationUrlAsync(provider, token, state.Nonce, state.CodeVerifier, ct), token);
    }

    /// <returns>AuthResultDto, hoặc TwoFactorRequiredDto kèm ticket khi tài khoản bật xác thực hai bước.</returns>
    public async Task<object> CompleteAsync(string provider, SsoCallbackRequest request, CancellationToken ct)
    {
        EnsureEnabled(provider);
        SsoState? state = Open<SsoState>(request.State);
        if (string.IsNullOrWhiteSpace(request.Code) || state is not { Purpose: StatePurpose } || state.Provider != provider || state.ExpiresAt < DateTime.UtcNow)
        {
            throw AppException.BadRequest("Phiên đăng nhập đã hết hạn. Vui lòng thử lại.");
        }

        SsoIdentity identity = await identities.RedeemAsync(provider, request.Code, state.Nonce, state.CodeVerifier, ct);
        UserEntity user = await FindOrLinkAsync(provider, identity, ct);
        AuthUserStore.EnsureCanSignIn(user);
        if (SessionService.RequiresTwoFactor(user))
        {
            _ = await context.SaveChangesAsync(ct);
            return new TwoFactorRequiredDto(user.Username, Seal(new SsoTicket(TicketPurpose, user.Id, DateTime.UtcNow.Add(TicketLifetime))));
        }

        return await sessions.SignInAsync(user, new DeviceInfo(request.DeviceId, request.DeviceName, request.Platform), ct);
    }

    public async Task<AuthResultDto> VerifyTwoFactorAsync(SsoTwoFactorRequest request, CancellationToken ct)
    {
        SsoTicket? ticket = Open<SsoTicket>(request.Ticket);
        UserEntity? user = ticket is { Purpose: TicketPurpose } && ticket.ExpiresAt > DateTime.UtcNow
            ? await context.UserEntities.Include(u => u.Employee).FirstOrDefaultAsync(u => u.Id == ticket.UserId, ct)
            : null;
        if (user == null)
        {
            throw AppException.BadRequest("Phiên đăng nhập đã hết hạn. Vui lòng thử lại.");
        }

        AuthUserStore.EnsureCanSignIn(user);
        await sessions.VerifyTwoFactorAsync(user, request.Code2fa ?? string.Empty, ct);
        return await sessions.SignInAsync(user, new DeviceInfo(request.DeviceId, request.DeviceName, request.Platform), ct);
    }

    private async Task<UserEntity> FindOrLinkAsync(string provider, SsoIdentity identity, CancellationToken ct)
    {
        bool google = provider == SsoProvider.Google;
        UserEntity? user = await context.UserEntities.Include(u => u.Employee)
            .FirstOrDefaultAsync(u => !u.IsDeleted && (google ? u.GoogleSubject : u.MicrosoftSubject) == identity.Subject, ct);
        if (user != null)
        {
            return user;
        }

        user = identity.VerifiedEmail == null ? null : await users.FindByLoginAsync(identity.VerifiedEmail, ct);
        if (user == null)
        {
            throw AppException.Forbidden("Email này chưa được cấp tài khoản HRM. Vui lòng liên hệ phòng Nhân sự.");
        }

        string? linked = google ? user.GoogleSubject : user.MicrosoftSubject;
        if (!string.IsNullOrEmpty(linked))
        {
            throw AppException.Forbidden("Tài khoản HRM đã liên kết với một tài khoản khác. Vui lòng liên hệ quản trị viên.");
        }

        if (google)
        {
            user.GoogleSubject = identity.Subject;
        }
        else
        {
            user.MicrosoftSubject = identity.Subject;
        }

        return user;
    }

    private void EnsureEnabled(string provider)
    {
        if (!identities.IsEnabled(provider))
        {
            throw AppException.NotFound("Cách đăng nhập này chưa được bật.");
        }
    }

    private string Seal<T>(T value) => protector.Protect(JsonSerializer.Serialize(value));

    private T? Open<T>(string? token) where T : class
    {
        try
        {
            return string.IsNullOrWhiteSpace(token) ? null : JsonSerializer.Deserialize<T>(protector.OpenSealed(token));
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or BusinessException)
        {
            return null;
        }
    }

    private static string Random() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    private sealed record SsoState(string Purpose, string Provider, string Nonce, string CodeVerifier, DateTime ExpiresAt);

    private sealed record SsoTicket(string Purpose, Guid UserId, DateTime ExpiresAt);
}

public sealed record SsoProviderStatusDto(bool Enabled);

public sealed record SsoStatusDto(SsoProviderStatusDto Google, SsoProviderStatusDto Microsoft);

/// <summary>Trình duyệt giữ State và so lại khi được chuyển về, để chặn đăng nhập giả mạo.</summary>
public sealed record SsoStartDto(string AuthorizationUrl, string State);

public class SsoCallbackRequest
{
    public string? Code { get; set; }
    public string? State { get; set; }
    public string? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public string? Platform { get; set; }
}

public class SsoTwoFactorRequest
{
    public string? Ticket { get; set; }
    public string? Code2fa { get; set; }
    public string? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public string? Platform { get; set; }
}
