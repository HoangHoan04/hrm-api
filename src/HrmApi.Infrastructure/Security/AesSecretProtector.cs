using System.Security.Cryptography;
using System.Text;
using HrmApi.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;

namespace HrmApi.Infrastructure.Security;

/// <summary>AES-256-GCM. Khóa lấy từ Encryption:Key, không có thì dẫn xuất từ JwtSettings:Secret.</summary>
public sealed class AesSecretProtector : ISecretProtector
{
    private const string Prefix = "enc1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key;

    public AesSecretProtector(IConfiguration configuration)
    {
        var secret = configuration["Encryption:Key"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            secret = configuration["JwtSettings:Secret"] ?? throw new InvalidOperationException("Chưa cấu hình JwtSettings:Secret (xem README).");
        }

        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret), 32, info: "hrm-integration-secrets"u8.ToArray());
    }

    public string Protect(string plaintext)
    {
        var input = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[NonceSize + TagSize + input.Length];
        RandomNumberGenerator.Fill(output.AsSpan(0, NonceSize));
        using AesGcm aes = new(_key, TagSize);
        aes.Encrypt(output.AsSpan(0, NonceSize), input, output.AsSpan(NonceSize + TagSize), output.AsSpan(NonceSize, TagSize));
        return Prefix + Convert.ToBase64String(output);
    }

    public string OpenSealed(string value)
        => value.StartsWith(Prefix, StringComparison.Ordinal) ? Unprotect(value) : throw new FormatException("Giá trị không được mã hóa.");

    public string Unprotect(string value)
    {
        if (!value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return value;
        }

        var input = Convert.FromBase64String(value[Prefix.Length..]);
        if (input.Length < NonceSize + TagSize)
        {
            throw new FormatException("Giá trị mã hóa bị cắt ngắn.");
        }

        var output = new byte[input.Length - NonceSize - TagSize];
        using AesGcm aes = new(_key, TagSize);
        try
        {
            aes.Decrypt(input.AsSpan(0, NonceSize), input.AsSpan(NonceSize + TagSize), input.AsSpan(NonceSize, TagSize), output);
        }
        catch (CryptographicException ex)
        {
            throw new BusinessException("Không giải mã được khóa đã lưu vì khóa mã hóa đã đổi. Vui lòng nhập lại khóa của dịch vụ.", ex);
        }

        return Encoding.UTF8.GetString(output);
    }
}
