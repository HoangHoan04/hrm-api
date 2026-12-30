using System.Security.Claims;
using HrmApi.Domain.Entities.Permission;

namespace HrmApi.Application.Common.Interfaces;

public interface IAccessTokenService
{
    /// <summary>Ký token truy cập. sessionId ghi vào claim sid để nhận ra phiên hiện tại.</summary>
    (string Token, int ExpiresInMinutes) Create(UserEntity user, Guid sessionId, IEnumerable<string> roles, IEnumerable<string> permissions);

    /// <summary>Danh tính như trong token truy cập, dùng khi Core gọi sang thay mặt một người.</summary>
    ClaimsPrincipal CreatePrincipal(UserEntity user, IEnumerable<string> roles, IEnumerable<string> permissions);
}
