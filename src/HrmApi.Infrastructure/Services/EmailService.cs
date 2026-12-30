using HrmApi.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;

namespace HrmApi.Infrastructure.Services
{
    public class EmailService : IEmailService
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<EmailService> _logger;

        public EmailService(IConfiguration configuration, ILogger<EmailService> logger)
        {
            _configuration = configuration;
            _logger = logger;
        }

        public async Task SendEmailAsync(string to, string subject, string body)
        {
            if (string.IsNullOrWhiteSpace(Setting("Host", "SMTP_HOST")))
            {
                // Chưa có SMTP thì ghi nội dung ra log để thử trên máy dev. Có SMTP thì không ghi, vì nội dung chứa mã OTP.
                _logger.LogWarning("SMTP chưa cấu hình, email không được gửi. Tới: {To}. Tiêu đề: {Subject}. Nội dung: {Body}", to, subject, body);
                return;
            }

            try
            {
                await DeliverAsync(to, subject, body);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi gửi email tới {To}", to);
            }
        }

        public async Task DeliverAsync(string to, string subject, string body, EmailAttachment? attachment = null)
        {
            var host = Setting("Host", "SMTP_HOST");
            if (string.IsNullOrWhiteSpace(host))
            {
                throw new MessageSendException("Chưa cấu hình SMTP.", permanent: true);
            }

            var username = Setting("Username", "SMTP_USERNAME");
            using var client = new SmtpClient(host, int.TryParse(Setting("Port", "SMTP_PORT"), out var port) ? port : 587)
            {
                EnableSsl = !bool.TryParse(Setting("EnableSsl", "SMTP_ENABLE_SSL"), out var ssl) || ssl,
                UseDefaultCredentials = false,
            };
            if (!string.IsNullOrEmpty(username))
            {
                client.Credentials = new NetworkCredential(username, Setting("Password", "SMTP_PASSWORD"));
            }

            using var message = new MailMessage
            {
                From = new MailAddress(Setting("FromEmail", "SMTP_FROM_EMAIL") ?? "no-reply@hrm.com", _configuration["SmtpSettings:FromName"]),
                Subject = subject,
                Body = body,
                IsBodyHtml = true,
            };
            message.To.Add(to);
            if (attachment != null)
            {
                message.Attachments.Add(new Attachment(new MemoryStream(attachment.Content), attachment.FileName, attachment.ContentType));
            }

            await client.SendMailAsync(message);
            _logger.LogInformation("Gửi email thành công tới: {To}", to);
        }

        private string? Setting(string key, string environmentName)
            => _configuration[$"SmtpSettings:{key}"] ?? Environment.GetEnvironmentVariable(environmentName);
    }
}
