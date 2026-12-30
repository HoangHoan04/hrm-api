using System.Security.Claims;
using System.Text.Encodings.Web;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Features.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HrmApi.WebApi.Authorization;

/// <summary>Xác thực hệ thống ngoài bằng header X-Api-Key. Chỉ dùng cho api/v1/external, không thay được đăng nhập của người dùng.</summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IApplicationDbContext context)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string HeaderName = "X-Api-Key";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var value = Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(value))
        {
            return AuthenticateResult.NoResult();
        }

        var hash = CreateApiClientKeyCommandHandler.HashKey(value.Trim());
        var key = await context.ApiClientKeyEntities.AsNoTracking()
            .FirstOrDefaultAsync(x => x.KeyHash == hash && !x.IsDeleted && x.IsActive, Context.RequestAborted);
        if (key == null || key.ExpiresAt < DateTime.UtcNow)
        {
            return AuthenticateResult.Fail("Khóa API không hợp lệ hoặc đã hết hạn.");
        }

        List<Claim> claims = [new(ClaimTypes.Name, $"api:{key.Name}")];
        if (key.CompanyId.HasValue)
        {
            claims.Add(new Claim("companyId", key.CompanyId.Value.ToString()));
        }

        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }
}
