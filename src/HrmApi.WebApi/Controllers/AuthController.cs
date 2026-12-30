using HrmApi.Application.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers;

[ApiController]
[Route("api/v1/auth")]
[Route("api/auth")]
[Route("api/v1/admin/auth")]
[Route("api/admin/auth")]
[Route("api/v1/mobile/auth")]
[Route("api/mobile/auth")]
public class AuthController(SessionService sessions, PasswordService passwords, TwoFactorService twoFactor, ProfileService profile, SsoService sso) : ControllerBase
{
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct) => Ok(await sessions.LoginAsync(request, ct));

    [HttpGet("sso/status")]
    public IActionResult GetSsoStatus() => Ok(sso.GetStatus());

    [HttpPost("sso/{provider}/start")]
    public async Task<IActionResult> StartSso(string provider, CancellationToken ct) => Ok(await sso.StartAsync(provider, ct));

    [HttpPost("sso/{provider}/callback")]
    public async Task<IActionResult> CompleteSso(string provider, [FromBody] SsoCallbackRequest request, CancellationToken ct)
        => Ok(await sso.CompleteAsync(provider, request, ct));

    [HttpPost("sso/verify-2fa")]
    public async Task<IActionResult> VerifySsoTwoFactor([FromBody] SsoTwoFactorRequest request, CancellationToken ct)
        => Ok(await sso.VerifyTwoFactorAsync(request, ct));

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequest request, CancellationToken ct) => Ok(await sessions.RefreshAsync(request, ct));

    [HttpPost("logout")]
    public async Task<IActionResult> Logout([FromBody] LogoutRequest request, CancellationToken ct)
    {
        await sessions.LogoutAsync(request, ct);
        return Ok(new AuthMessageDto("Đăng xuất thành công."));
    }

    [Authorize]
    [HttpGet("me")]
    [HttpGet("profile")]
    public async Task<IActionResult> GetCurrentUser(CancellationToken ct) => Ok(await profile.GetAsync(ct));

    [Authorize]
    [HttpPost("update-profile")]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request, CancellationToken ct) => Ok(await profile.UpdateAsync(request, ct));

    [Authorize]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct) => Ok(await passwords.ChangeAsync(request, ct));

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken ct) => Ok(await passwords.SendOtpAsync(request, ct));

    [HttpPost("verify-reset-otp")]
    public async Task<IActionResult> VerifyResetOtp([FromBody] VerifyResetOtpRequest request, CancellationToken ct)
    {
        await passwords.VerifyOtpAsync(request, ct);
        return Ok(new { success = true });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken ct) => Ok(await passwords.ResetAsync(request, ct));

    [Authorize]
    [HttpPost("2fa/setup")]
    public async Task<IActionResult> SetupTwoFactor(CancellationToken ct) => Ok(await twoFactor.SetupAsync(ct));

    [Authorize]
    [HttpPost("2fa/enable")]
    public async Task<IActionResult> EnableTwoFactor([FromBody] TwoFactorCodeRequest request, CancellationToken ct) => Ok(await twoFactor.EnableAsync(request, ct));

    [Authorize]
    [HttpPost("2fa/disable")]
    public async Task<IActionResult> DisableTwoFactor([FromBody] TwoFactorDisableRequest request, CancellationToken ct) => Ok(await twoFactor.DisableAsync(request, ct));

    [Authorize]
    [HttpGet("sessions")]
    public async Task<IActionResult> GetSessions([FromQuery] bool includeRevoked, CancellationToken ct) => Ok(await sessions.ListAsync(includeRevoked, ct));

    [Authorize]
    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> RevokeSession(Guid id, CancellationToken ct)
    {
        await sessions.RevokeAsync(id, ct);
        return Ok(new AuthMessageDto("Đã thu hồi phiên đăng nhập."));
    }
}
