namespace HrmApi.Application.Common.Interfaces
{
    public interface ICurrentUserService
    {
        Guid? UserId { get; }

        /// <summary>Phiên đăng nhập hiện tại (claim sid). Token phát hành trước v2 không có.</summary>
        Guid? SessionId { get; }
        Guid? EmployeeId { get; }
        Guid? CompanyId { get; }
        Guid? BranchId { get; }
        string? UserCode { get; }
        string? Username { get; }
        string? IpAddress { get; }
        string? UserAgent { get; }

        IReadOnlyList<string> Roles { get; }
        IReadOnlyList<string> Permissions { get; }
        bool IsAdmin { get; }
        bool HasPermission(string code);
    }
}
