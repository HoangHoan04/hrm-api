using HrmApi.Application.DTOs.Salary;

namespace HrmApi.Application.Common.Interfaces
{
    public sealed record PayslipCompany(string Name, string? Address, string? TaxCode);

    public interface IPayslipPdfRenderer
    {
        byte[] Render(SalaryDto salary, PayslipCompany company);
    }
}
