using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.DTOs.Salary;
using HrmApi.Application.Features.Salaries.Queries;
using HrmApi.Domain.Entities.Notification;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Text;

namespace HrmApi.Application.Features.Salaries
{
    public sealed record PayslipFile(string FileName, byte[] Content);

    /// <summary>Tạo file PDF phiếu lương từ số liệu đang lưu. Không kiểm tra quyền, nơi gọi phải kiểm tra trước.</summary>
    public sealed class PayslipBuilder(IApplicationDbContext context, IPayslipPdfRenderer renderer)
    {
        public async Task<PayslipFile?> BuildAsync(Guid salaryId, CancellationToken cancellationToken)
        {
            SalaryEntity? entity = await context.SalaryEntities.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == salaryId && !x.IsDeleted, cancellationToken);
            return entity == null ? null : await BuildAsync((await SalaryQueryHelper.MapAsync(context, [entity], cancellationToken))[0], cancellationToken);
        }

        public async Task<PayslipFile> BuildAsync(SalaryDto salary, CancellationToken cancellationToken)
        {
            PayslipCompany? company = await context.CompanyEntities.AsNoTracking()
                .Where(x => x.Id == salary.CompanyId)
                .Select(x => new PayslipCompany(x.Name, x.Address, x.TaxCode))
                .FirstOrDefaultAsync(cancellationToken);
            return new PayslipFile(
                $"phieu-luong-{salary.EmployeeCode}-{salary.PeriodCode}.pdf",
                renderer.Render(salary, company ?? new PayslipCompany(salary.CompanyName ?? string.Empty, null, null)));
        }
    }

    /// <summary>Địa chỉ tải phiếu lương dùng một lúc ngắn, để ứng dụng điện thoại mở bằng trình duyệt mà không cần đăng nhập.</summary>
    public static class PayslipLink
    {
        private const string Purpose = "payslip";
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

        public static string Create(ISecretProtector protector, Guid salaryId)
        {
            string sealedValue = protector.Protect($"{Purpose}|{salaryId}|{DateTimeOffset.UtcNow.Add(Lifetime).ToUnixTimeSeconds()}");
            return Base64Url.EncodeToString(Encoding.UTF8.GetBytes(sealedValue));
        }

        public static Guid? Read(ISecretProtector protector, string token)
        {
            try
            {
                string[] parts = protector.OpenSealed(Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token))).Split('|');
                return parts.Length == 3 && parts[0] == Purpose
                    && long.Parse(parts[2], CultureInfo.InvariantCulture) >= DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                    ? Guid.Parse(parts[1])
                    : null;
            }
            catch (Exception ex) when (ex is FormatException or BusinessException)
            {
                return null;
            }
        }
    }

    public class GetPayslipPdfQuery : IRequest<PayslipFile?>
    {
        public Guid Id { get; set; }
    }

    public class GetPayslipPdfQueryHandler(IMediator mediator, PayslipBuilder builder) : IRequestHandler<GetPayslipPdfQuery, PayslipFile?>
    {
        public async Task<PayslipFile?> Handle(GetPayslipPdfQuery request, CancellationToken cancellationToken)
        {
            SalaryDto? salary = await mediator.Send(new GetSalaryByIdQuery { Id = request.Id }, cancellationToken);
            return salary == null ? null : await builder.BuildAsync(salary, cancellationToken);
        }
    }

    public class CreateMyPayslipLinkCommand : IRequest<PayslipLinkDto>
    {
        public Guid Id { get; set; }
    }

    public class PayslipLinkDto
    {
        /// <summary>Đường dẫn tương đối so với /api/v1.</summary>
        public string Path { get; set; } = string.Empty;
    }

    public class CreateMyPayslipLinkCommandHandler(IMediator mediator, ISecretProtector protector)
        : IRequestHandler<CreateMyPayslipLinkCommand, PayslipLinkDto>
    {
        public async Task<PayslipLinkDto> Handle(CreateMyPayslipLinkCommand request, CancellationToken cancellationToken)
        {
            SalaryDto salary = await mediator.Send(new GetMySalaryDetailQuery { Id = request.Id }, cancellationToken)
                ?? throw new BusinessException("Không tìm thấy phiếu lương.");
            return new PayslipLinkDto { Path = $"/payslip-file/{PayslipLink.Create(protector, salary.Id)}" };
        }
    }

    public class GetPayslipByLinkQuery : IRequest<PayslipFile?>
    {
        public string Token { get; set; } = string.Empty;
    }

    public class GetPayslipByLinkQueryHandler(ISecretProtector protector, PayslipBuilder builder) : IRequestHandler<GetPayslipByLinkQuery, PayslipFile?>
    {
        public async Task<PayslipFile?> Handle(GetPayslipByLinkQuery request, CancellationToken cancellationToken)
        {
            return PayslipLink.Read(protector, request.Token) is { } id ? await builder.BuildAsync(id, cancellationToken) : null;
        }
    }

    public class SendPayslipEmailsCommand : IRequest<SendPayslipEmailsResultDto>
    {
        public int? Year { get; set; }
        public int? Month { get; set; }
        public Guid? CompanyId { get; set; }

        /// <summary>Chỉ gửi những phiếu này; trống thì gửi cả kỳ.</summary>
        public List<Guid>? SalaryIds { get; set; }

        /// <summary>Gửi lại cả phiếu đã gửi rồi.</summary>
        public bool Resend { get; set; }
    }

    public class SendPayslipEmailsResultDto
    {
        public int Queued { get; set; }
        public int AlreadySent { get; set; }

        /// <summary>Mã nhân viên chưa có email nào trong hồ sơ.</summary>
        public List<string> MissingEmail { get; set; } = [];
    }

    public class SendPayslipEmailsCommandHandler(IApplicationDbContext context, IActionLogService actionLog)
        : IRequestHandler<SendPayslipEmailsCommand, SendPayslipEmailsResultDto>
    {
        public async Task<SendPayslipEmailsResultDto> Handle(SendPayslipEmailsCommand request, CancellationToken cancellationToken)
        {
            bool byIds = request.SalaryIds is { Count: > 0 };
            if (!byIds && (request.Year is null || request.Month is null or < 1 or > 12))
            {
                throw new BusinessException("Vui lòng chọn kỳ lương hoặc phiếu lương cần gửi.");
            }

            List<Guid> ids = request.SalaryIds ?? [];
            var salaries = await context.SalaryEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && (x.Status == SalaryStatus.Approved || x.Status == SalaryStatus.Paid)
                    && (byIds ? ids.Contains(x.Id) : x.Year == request.Year && x.Month == request.Month)
                    && (request.CompanyId == null || x.CompanyId == request.CompanyId))
                .Select(x => new
                {
                    x.Id,
                    x.Year,
                    x.Month,
                    x.PayslipEmailedAt,
                    x.Employee!.Code,
                    Name = x.Employee.FullName ?? x.Employee.LastName + " " + x.Employee.FirstName,
                    Email = x.Employee.CompanyEmail ?? x.Employee.Email,
                })
                .ToListAsync(cancellationToken);
            if (salaries.Count == 0)
            {
                throw new BusinessException("Không có phiếu lương đã duyệt để gửi.");
            }

            List<Guid> salaryIds = salaries.Select(x => x.Id).ToList();
            HashSet<Guid> waiting = (await context.OutboxMessageEntities.AsNoTracking()
                .Where(x => x.PayslipSalaryId != null && salaryIds.Contains(x.PayslipSalaryId.Value) && x.Status == OutboxStatus.Pending)
                .Select(x => x.PayslipSalaryId!.Value)
                .ToListAsync(cancellationToken)).ToHashSet();

            SendPayslipEmailsResultDto result = new();
            foreach (var salary in salaries)
            {
                if (waiting.Contains(salary.Id) || (salary.PayslipEmailedAt.HasValue && !request.Resend))
                {
                    result.AlreadySent++;
                }
                else if (string.IsNullOrWhiteSpace(salary.Email))
                {
                    result.MissingEmail.Add(salary.Code);
                }
                else
                {
                    _ = context.OutboxMessageEntities.Add(new OutboxMessageEntity
                    {
                        Channel = OutboxChannel.Email,
                        Recipient = salary.Email.Trim(),
                        Subject = $"Phiếu lương tháng {salary.Month:D2}/{salary.Year}",
                        Body = $"<p>Chào {WebUtility.HtmlEncode(salary.Name)},</p><p>Phiếu lương tháng {salary.Month:D2}/{salary.Year} của bạn nằm trong file đính kèm. "
                            + "Nếu có chỗ chưa rõ, bạn mở mục Phiếu lương trên ứng dụng và gửi thắc mắc ở đúng dòng cần hỏi.</p>",
                        EventType = NotificationType.Payslip,
                        PayslipSalaryId = salary.Id,
                    });
                    result.Queued++;
                }
            }

            _ = await context.SaveChangesAsync(cancellationToken);
            await actionLog.LogActionAsync(
                ActionType.UPDATE, "SalaryEntity", null, null, new { request.Year, request.Month, result.Queued, result.AlreadySent }, "Gửi phiếu lương qua email");
            return result;
        }
    }

    /// <summary>Phiếu lương dạng trang web, cho nơi chưa dùng PDF.</summary>
    public static class PayslipHtml
    {
        public static string Render(SalaryDto salary)
        {
            StringBuilder sb = new();
            _ = sb.Append("<!DOCTYPE html><html lang='vi'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width'><title>Phiếu lương ")
                .Append(E(salary.PeriodCode)).Append("</title>")
                .Append("<style>body{font-family:Segoe UI,Arial,sans-serif;margin:24px}table{border-collapse:collapse;width:100%}")
                .Append("th,td{border:1px solid #ddd;padding:8px;text-align:left}th{background:#f5f5f5}.right{text-align:right}</style></head><body>")
                .Append("<h2>Phiếu lương tháng ").Append(salary.Month.ToString("D2", CultureInfo.InvariantCulture)).Append('/').Append(salary.Year).Append("</h2>")
                .Append("<p>").Append(E(salary.EmployeeCode)).Append(" - ").Append(E(salary.EmployeeName)).Append("</p>")
                .Append("<p>Ngày công: ").Append(Days(salary.ActualWorkingDays)).Append('/').Append(Days(salary.StandardWorkingDays)).Append("</p>");
            foreach ((string title, List<SalaryLineItemDto> lines, decimal total) in new[]
            {
                ("Thu nhập", salary.IncomeItems, salary.GrossSalary),
                ("Khấu trừ", salary.DeductionItems, salary.TotalDeduction),
            })
            {
                _ = sb.Append("<table><thead><tr><th>").Append(title).Append("</th><th class='right'>Số tiền</th></tr></thead><tbody>");
                foreach (SalaryLineItemDto line in lines)
                {
                    _ = sb.Append("<tr><td>").Append(E(line.ItemName)).Append(string.IsNullOrWhiteSpace(line.Note) ? "" : $"<br><small>{E(line.Note)}</small>")
                        .Append("</td><td class='right'>").Append(Money(line.Amount)).Append("</td></tr>");
                }

                _ = sb.Append("<tr><th>Tổng</th><th class='right'>").Append(Money(total)).Append("</th></tr></tbody></table><br>");
            }

            return sb.Append("<h3>Thực nhận: ").Append(Money(salary.NetSalary)).Append(' ').Append(E(salary.Currency)).Append("</h3></body></html>").ToString();
        }

        public static string Money(decimal value) => value.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN"));

        public static string Days(decimal? value) => value?.ToString("0.##", CultureInfo.GetCultureInfo("vi-VN")) ?? "-";

        private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
    }
}
