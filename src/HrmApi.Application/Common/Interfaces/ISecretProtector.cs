namespace HrmApi.Application.Common.Interfaces
{
    /// <summary>Mã hóa khóa của dịch vụ ngoài trước khi lưu vào CSDL.</summary>
    public interface ISecretProtector
    {
        string Protect(string plaintext);

        /// <summary>Giải mã; giá trị chưa từng mã hóa được trả nguyên.</summary>
        string Unprotect(string value);

        /// <summary>Giải mã nghiêm ngặt: từ chối giá trị không do Protect tạo ra. Dùng cho dữ liệu do phía khách gửi lên.</summary>
        string OpenSealed(string value);
    }

    public static class SecretProtectorExtensions
    {
        /// <summary>Chỉ để lộ 4 ký tự cuối, dùng cho mọi phản hồi API.</summary>
        public static string? Mask(this ISecretProtector protector, string? stored)
        {
            if (string.IsNullOrEmpty(stored))
            {
                return null;
            }

            string plaintext = protector.Unprotect(stored);
            return plaintext.Length <= 8 ? "********" : "********" + plaintext[^4..];
        }

        /// <summary>Giá trị để lưu: bỏ trống hoặc gửi lại chuỗi đã che thì giữ khóa cũ.</summary>
        public static string? Resolve(this ISecretProtector protector, string? input, string? stored)
        {
            input = input?.Trim();
            return string.IsNullOrEmpty(input) || input.StartsWith("********", StringComparison.Ordinal) ? stored : protector.Protect(input);
        }
    }
}
