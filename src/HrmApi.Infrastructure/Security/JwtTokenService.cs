using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Permission;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace HrmApi.Infrastructure.Security;

public sealed class JwtTokenService(IConfiguration configuration) : IAccessTokenService
{
    public (string Token, int ExpiresInMinutes) Create(UserEntity user, Guid sessionId, IEnumerable<string> roles, IEnumerable<string> permissions)
    {
        var secret = configuration["JwtSettings:Secret"]
            ?? throw new InvalidOperationException("Chưa cấu hình JwtSettings:Secret.");
        var issuer = configuration["JwtSettings:Issuer"] ?? JwtDefaults.Issuer;
        var audience = configuration["JwtSettings:Audience"] ?? JwtDefaults.Audience;
        var expiryMinutes = int.TryParse(configuration["JwtSettings:ExpiryInMinutes"], out var exp) ? exp : 720;

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: [.. BuildClaims(user, roles, permissions), new Claim(JwtRegisteredClaimNames.Sid, sessionId.ToString())],
            expires: DateTime.UtcNow.AddMinutes(expiryMinutes),
            signingCredentials: creds
        );

        return (new JwtSecurityTokenHandler().WriteToken(token), expiryMinutes);
    }

    public ClaimsPrincipal CreatePrincipal(UserEntity user, IEnumerable<string> roles, IEnumerable<string> permissions)
        => new(new ClaimsIdentity(BuildClaims(user, roles, permissions), "Core"));

    private static List<Claim> BuildClaims(UserEntity user, IEnumerable<string> roles, IEnumerable<string> permissions)
    {
        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim("username", user.Username),
            new Claim("type", user.Type ?? "EMPLOYEE"),
        };

        if (!string.IsNullOrEmpty(user.Email))
        {
            claims.Add(new Claim(ClaimTypes.Email, user.Email));
            claims.Add(new Claim("email", user.Email));
        }

        if (user.CompanyId.HasValue)
        {
            claims.Add(new Claim("companyId", user.CompanyId.Value.ToString()));
        }

        if (user.BranchId.HasValue)
        {
            claims.Add(new Claim("branchId", user.BranchId.Value.ToString()));
        }

        if (user.EmployeeId.HasValue)
        {
            claims.Add(new Claim("employeeId", user.EmployeeId.Value.ToString()));
        }

        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
            claims.Add(new Claim("roles", role));
        }

        foreach (var perm in permissions)
        {
            claims.Add(new Claim("permission", perm));
        }

        return claims;
    }
}
