using System.Text.Json;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Organization;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Entities.Timekeeping;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class PayrollTests(ApiFactory api)
{
    private async Task<JsonElement> PreviewAsync(int year, int month, decimal basicSalary, int? region)
    {
        var companyId = await api.WithDbAsync(async db =>
        {
            CompanyEntity company = new() { Code = $"CT{Guid.NewGuid():N}"[..10], Name = "Công ty thử" };
            BranchEntity branch = new() { Code = $"CN{Guid.NewGuid():N}"[..10], Name = "Chi nhánh", CompanyId = company.Id, MinimumWageRegion = region };
            EmployeeEntity employee = new()
            {
                Code = $"NV{Guid.NewGuid():N}"[..10],
                FirstName = "An",
                LastName = "Nguyễn",
                FullName = "Nguyễn An",
                CompanyId = company.Id,
                BranchId = branch.Id,
            };
            db.AddRange(company, branch, employee,
                new SalaryConfigEntity
                {
                    Code = $"SC{Guid.NewGuid():N}"[..10],
                    Name = "Chuẩn",
                    CompanyId = company.Id,
                    IsActive = true,
                    StandardWorkingDays = 26,
                    BhxhEmployeeRate = 8,
                    BhytEmployeeRate = 1.5m,
                    BhtnEmployeeRate = 1,
                },
                new EmployeeSalaryHistoryEntity { EmployeeId = employee.Id, NewBasicSalary = basicSalary, EffectiveDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
                new TimekeepingSummaryEntity { EmployeeId = employee.Id, CompanyId = company.Id, BranchId = branch.Id, Year = year, Month = month, WorkingDays = 26, PaidDays = 26 });
            await db.SaveChangesAsync();
            return company.Id;
        });
        var admin = await api.LoginAsync();
        var preview = await admin.PostJsonAsync("/api/v1/salary/preview-run", new { year, month, companyId });
        return preview.GetProperty("items")[0];
    }

    private static decimal Line(JsonElement item, string code)
        => item.GetProperty("lineItems").EnumerateArray().Single(x => x.GetProperty("itemCode").GetString() == code).GetProperty("amount").GetDecimal();

    [Theory]
    [InlineData(2026, 12, null, 1_062_000)]
    [InlineData(2027, 1, null, 1_140_000)]
    [InlineData(2027, 1, 3, 890_000)]
    public async Task Bảo_hiểm_thất_nghiệp_theo_mức_trần_của_kỳ_và_vùng(int year, int month, int? region, decimal expected)
    {
        var item = await PreviewAsync(year, month, 150_000_000m, region);
        Assert.Equal(expected, Line(item, "BHTN"));
        Assert.Empty(item.GetProperty("warnings").EnumerateArray());
    }

    [Theory]
    [InlineData(2026, 12, 1, 0)]
    [InlineData(2027, 1, 1, 1)]
    [InlineData(2027, 1, 2, 0)]
    public async Task Cảnh_báo_lương_dưới_mức_tối_thiểu_vùng(int year, int month, int region, int warnings)
    {
        var item = await PreviewAsync(year, month, 5_500_000m, region);
        Assert.Equal(warnings, item.GetProperty("warnings").GetArrayLength());
    }
}
