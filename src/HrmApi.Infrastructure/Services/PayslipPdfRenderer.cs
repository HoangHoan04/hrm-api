using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.DTOs.Salary;
using HrmApi.Application.Features.Salaries;
using SkiaSharp;
using static HrmApi.Infrastructure.Services.PdfPage;

namespace HrmApi.Infrastructure.Services;

/// <summary>Vẽ phiếu lương khổ A4. Nhiều dòng quá thì tự sang trang.</summary>
public sealed class PayslipPdfRenderer : IPayslipPdfRenderer
{
    private const float RowHeight = 19;

    public byte[] Render(SalaryDto salary, PayslipCompany company)
    {
        using MemoryStream stream = new();
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata
        {
            Title = $"Phiếu lương {salary.PeriodCode}",
            Creation = DateTime.UtcNow,
        }))
        {
            PdfPage page = new(document);
            page.Text(company.Name, Margin, 11, Bold, Ink);
            page.Down(15);
            foreach (var line in new[] { company.Address, string.IsNullOrWhiteSpace(company.TaxCode) ? null : $"Mã số thuế: {company.TaxCode}" })
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    page.Text(line, Margin, 8.5f, Regular, Muted);
                    page.Down(13);
                }
            }

            page.Down(24);
            page.Text($"PHIẾU LƯƠNG THÁNG {salary.Month:D2}/{salary.Year}", Width / 2, 15, Bold, Ink, SKTextAlign.Center);
            page.Down(28);
            Info(page, "Nhân viên", $"{salary.EmployeeCode} - {salary.EmployeeName}", "Ngày công", $"{PayslipHtml.Days(salary.ActualWorkingDays)}/{PayslipHtml.Days(salary.StandardWorkingDays)}");
            Info(page, "Bộ phận", First(salary.DepartmentName, salary.BranchName), "Lương đóng bảo hiểm", salary.InsuranceSalary.HasValue ? PayslipHtml.Money(salary.InsuranceSalary.Value) : "-");
            Info(page, "Chức danh", First(salary.PositionName), "Ngày trả lương", salary.PayDate?.ToString("dd/MM/yyyy") ?? "-");
            page.Down(8);

            Table(page, "THU NHẬP", salary.IncomeItems, "Tổng thu nhập", salary.GrossSalary);
            Table(page, "KHẤU TRỪ", salary.DeductionItems, "Tổng khấu trừ", salary.TotalDeduction);

            page.Need(44);
            page.Fill(Margin, 30, new SKColor(0xEF, 0xF6, 0xFF));
            page.Down(20);
            page.Text("THỰC NHẬN", Margin + 8, 11, Bold, Ink);
            page.Text($"{PayslipHtml.Money(salary.NetSalary)} {salary.Currency}", Right - 8, 12, Bold, Ink, SKTextAlign.Right);
            page.Down(34);
            page.Text("Có chỗ chưa rõ, bạn gửi thắc mắc ở mục Phiếu lương trên ứng dụng.", Margin, 8.5f, Regular, Muted);
            document.EndPage();
        }

        return stream.ToArray();
    }

    private static void Info(PdfPage page, string leftLabel, string leftValue, string rightLabel, string rightValue)
    {
        page.Text(leftLabel, Margin, 9, Regular, Muted);
        page.Text(leftValue, Margin + 68, 9, Regular, Ink, maxWidth: 215);
        page.Text(rightLabel, 345, 9, Regular, Muted);
        page.Text(rightValue, Right, 9, Regular, Ink, SKTextAlign.Right);
        page.Down(16);
    }

    private static void Table(PdfPage page, string title, List<SalaryLineItemDto> lines, string totalLabel, decimal total)
    {
        page.Need(RowHeight * 3);
        page.Fill(Margin, RowHeight, new SKColor(0xF3, 0xF4, 0xF6));
        page.Down(13);
        page.Text(title, Margin + 8, 9, Bold, Ink);
        page.Text("Số tiền", Right - 8, 9, Bold, Ink, SKTextAlign.Right);
        page.Down(RowHeight);
        foreach (var line in lines)
        {
            page.Need(RowHeight);
            page.Text(line.ItemName, Margin + 8, 9, Regular, Ink, maxWidth: 200);
            page.Text(line.Note, Margin + 216, 7.5f, Regular, Muted, maxWidth: 185);
            page.Text(PayslipHtml.Money(line.Amount), Right - 8, 9, Regular, Ink, SKTextAlign.Right);
            page.Rule(6);
            page.Down(RowHeight);
        }

        page.Text(totalLabel, Margin + 8, 9, Bold, Ink);
        page.Text(PayslipHtml.Money(total), Right - 8, 9, Bold, Ink, SKTextAlign.Right);
        page.Down(24);
    }

    private static string First(params string?[] values) => values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "-";
}
