using System.Text;

namespace HrmApi.WebApi.Configuration;

/// <summary>
/// Các giá trị bí mật không có mặc định trong mã nguồn: thiếu thì dừng ngay khi khởi động, báo đủ những khóa còn thiếu.
/// </summary>
public static class RequiredSecrets
{
    private const int MinJwtSecretBytes = 32;

    public static void EnsureConfigured(IConfiguration configuration)
    {
        List<string> problems = [];

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection")))
        {
            problems.Add("ConnectionStrings__DefaultConnection: chưa có chuỗi kết nối PostgreSQL");
        }

        if (Encoding.UTF8.GetByteCount(configuration["JwtSettings:Secret"] ?? string.Empty) < MinJwtSecretBytes)
        {
            problems.Add($"JwtSettings__Secret: cần từ {MinJwtSecretBytes} byte");
        }

        if (string.IsNullOrWhiteSpace(configuration["AuthSettings:DefaultEmployeePassword"]))
        {
            problems.Add("AuthSettings__DefaultEmployeePassword: chưa có mật khẩu ban đầu cho nhân viên");
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "Thiếu cấu hình bí mật. Chép HrmApi.WebApi/.env.example thành HrmApi.WebApi/.env rồi điền:"
                + Environment.NewLine + " - " + string.Join(Environment.NewLine + " - ", problems));
        }
    }
}
