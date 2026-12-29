using HrmApi.Domain.Entities.Permission;

namespace HrmApi.Application.Common.Interfaces;

public interface IAccessTokenService
{
    /// <summary>Ký token truy cập. sessionId ghi vào claim sid để nhận ra phiên hiện tại.</summary>
    (string Token, int ExpiresInMinutes) Create(UserEntity user, Guid sessionId, IEnumerable<string> roles, IEnumerable<string> permissions);
}
