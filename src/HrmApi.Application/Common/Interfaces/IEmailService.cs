namespace HrmApi.Application.Common.Interfaces
{
    public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

    public interface IEmailService
    {
        /// <summary>Gửi, lỗi thì chỉ ghi log.</summary>
        Task SendEmailAsync(string to, string subject, string body);

        /// <summary>Gửi, lỗi hoặc chưa cấu hình SMTP thì ném ngoại lệ để hàng đợi thử lại.</summary>
        Task DeliverAsync(string to, string subject, string body, EmailAttachment? attachment = null);
    }
}
