using HrmApi.Domain.Entities.Permission;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace HrmApi.Infrastructure.Persistence;

/// <summary>
/// Migration tạo tài khoản admin với hash không khớp mật khẩu nào. Bước này đặt mật khẩu lần đầu từ SEED_ADMIN_PASSWORD.
/// Không động tới tài khoản admin đã có mật khẩu.
/// </summary>
public static class AdminPasswordBootstrap
{
    /// <summary>Giá trị PasswordHash do migration ghi: base64 hợp lệ nhưng không khớp mật khẩu nào.</summary>
    private const string UnsetPasswordHash = "AA==";

    public static async Task ApplyAsync(
        ApplicationDbContext context,
        IConfiguration configuration,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        UserEntity? admin = await context.UserEntities
            .FirstOrDefaultAsync(u => u.Username.ToLower() == "admin" && u.PasswordHash == UnsetPasswordHash, cancellationToken);
        if (admin == null)
        {
            return;
        }

        string? password = configuration["SEED_ADMIN_PASSWORD"];
        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Tài khoản admin chưa có mật khẩu nên chưa đăng nhập được. Đặt SEED_ADMIN_PASSWORD trong .env rồi khởi động lại.");
            return;
        }

        admin.PasswordHash = new PasswordHasher<UserEntity>().HashPassword(admin, password);
        admin.MustChangePassword = true;
        admin.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Đã đặt mật khẩu lần đầu cho tài khoản admin từ SEED_ADMIN_PASSWORD.");
    }
}
