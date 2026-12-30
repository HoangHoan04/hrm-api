namespace HrmApi.Application.Common.Helpers
{
    public static class PhoneHelper
    {
        /// <summary>Đưa số Việt Nam về dạng 84xxxxxxxxx; trả null nếu không phải số hợp lệ.</summary>
        public static string? ToInternational(string? phone)
        {
            string digits = new([.. (phone ?? string.Empty).Where(char.IsAsciiDigit)]);
            if (digits.StartsWith("0084", StringComparison.Ordinal))
            {
                digits = digits[2..];
            }
            else if (digits.StartsWith('0'))
            {
                digits = "84" + digits[1..];
            }

            return digits.Length is >= 11 and <= 12 && digits.StartsWith("84", StringComparison.Ordinal) ? digits : null;
        }
    }
}
