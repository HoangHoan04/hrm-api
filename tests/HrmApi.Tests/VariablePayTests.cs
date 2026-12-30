using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Application.Features.VariablePay;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class VariablePayTests(ApiFactory api)
{
    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("-(2 - 5) * 2", 6)]
    [InlineData("IF(A >= 26, 500000, 0)", 500000)]
    [InlineData("if(a < 26 or b = 0, 1, 2)", 2)]
    [InlineData("ROUND(1234567, -3)", 1235000)]
    [InlineData("MIN(A; B) + MAX(1, 2, 3)", 13)]
    [InlineData("A * 10%", 2.6)]
    [InlineData("IF(B = 0, A / 0, 7)", 7)]
    public void Tính_đúng_công_thức(string text, double expected)
        => Assert.Equal((decimal)expected, FormulaExpression.Parse(text).Evaluate(new Dictionary<string, decimal> { ["A"] = 26, ["B"] = 10 }));

    [Theory]
    [InlineData("")]
    [InlineData("1 +")]
    [InlineData("(1")]
    [InlineData("1 2")]
    [InlineData("EXEC(1)")]
    [InlineData("IF(1, 2)")]
    [InlineData("1.2.3")]
    [InlineData("LUONG $ 2")]
    public void Báo_lỗi_công_thức_sai(string text) => Assert.Throws<FormulaException>(() => FormulaExpression.Parse(text));

    [Fact]
    public void Không_tràn_bộ_nhớ_khi_lồng_ngoặc_quá_sâu()
        => Assert.Throws<FormulaException>(() => FormulaExpression.Parse(new string('(', 1000) + "1" + new string(')', 1000)));

    private async Task<(Guid CompanyId, Guid EmployeeId, string Code)> PersonAsync(int year, int month, decimal basic)
    {
        Guid companyId = await api.CompanyAsync();
        (Guid id, _) = await api.EmployeeAsync(companyId);
        string code = await api.WithDbAsync(async db =>
        {
            db.AddRange(
                new SalaryConfigEntity { Code = People.Code("SC"), Name = "Chuẩn", CompanyId = companyId, StandardWorkingDays = 26 },
                new TimekeepingSummaryEntity { EmployeeId = id, CompanyId = companyId, Year = year, Month = month, WorkingDays = 26, PaidDays = 26, LateDays = 2 });
            if (basic > 0)
            {
                db.Add(new EmployeeSalaryHistoryEntity { EmployeeId = id, NewBasicSalary = basic, EffectiveDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
            }

            await db.SaveChangesAsync();
            return await db.EmployeeEntities.Where(x => x.Id == id).Select(x => x.Code).FirstAsync();
        });
        return (companyId, id, code);
    }

    private static JsonElement[] Lines(JsonElement item, string code)
        => [.. item.GetProperty("lineItems").EnumerateArray().Where(x => x.GetProperty("itemCode").GetString() == code)];

    [Fact]
    public async Task Công_thức_chạy_thử_rồi_vào_bảng_lương()
    {
        var person = await PersonAsync(2026, 7, 20_000_000m);
        var admin = await api.LoginAsync();
        object formula = new { code = "chuyen_can", name = "Chuyên cần", expression = "IF(NGAY_DI_MUON <= 2, 500000, 0)", companyId = person.CompanyId, isTaxable = false, isActive = true };
        var tried = await admin.PostJsonAsync("/api/v1/salary-formula/try", new { formula, employeeId = person.EmployeeId, year = 2026, month = 7 });
        Assert.Equal(500_000m, tried.GetProperty("value").GetDecimal());
        Assert.Equal(500_000m, tried.GetProperty("netAfter").GetDecimal() - tried.GetProperty("netBefore").GetDecimal());

        await admin.PostJsonAsync("/api/v1/salary-formula/save", formula);
        await admin.PostJsonAsync("/api/v1/salary-formula/save", new { code = "OVERTIME", name = "Tăng ca khoán", expression = "CHUYEN_CAN * 2", displayOrder = 5, companyId = person.CompanyId, isActive = true });
        var item = (await admin.PostJsonAsync("/api/v1/salary/preview-run", new { year = 2026, month = 7, person.CompanyId })).GetProperty("items")[0];
        Assert.Equal(500_000m, Lines(item, "CHUYEN_CAN").Single().GetProperty("amount").GetDecimal());
        Assert.False(Lines(item, "CHUYEN_CAN").Single().GetProperty("isTaxable").GetBoolean());
        Assert.Equal(1_000_000m, Lines(item, "OVERTIME").Single().GetProperty("amount").GetDecimal());

        foreach (var (code, expression) in new[] { ("PIT", "1"), ("X1", "KHONG_CO + 1"), ("X1", "LUONG_CO_BAN +"), ("CHUYEN_CAN", "1") })
        {
            var bad = await admin.PostAsJsonAsync("/api/v1/salary-formula/save", new { code, name = "Sai", expression, companyId = person.CompanyId });
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }
    }

    [Fact]
    public async Task Phụ_cấp_không_chịu_thuế_và_có_đóng_bảo_hiểm_được_tính_đúng()
    {
        var person = await PersonAsync(2026, 7, 30_000_000m);
        await api.WithDbAsync(async db =>
        {
            db.AddRange(
                new AllowanceEntity { Code = "AN_TRUA", Name = "Ăn trưa", CompanyId = person.CompanyId, DefaultAmount = 1_000_000, IsTaxable = false },
                new AllowanceEntity { Code = "TRACH_NHIEM", Name = "Trách nhiệm", CompanyId = person.CompanyId, DefaultAmount = 2_000_000, IsTaxable = true, IsInsurable = true });
            return await db.SaveChangesAsync();
        });
        var item = (await (await api.LoginAsync()).PostJsonAsync("/api/v1/salary/preview-run", new { year = 2026, month = 7, person.CompanyId })).GetProperty("items")[0];
        Assert.Equal(2_560_000m, Lines(item, "BHXH").Single().GetProperty("amount").GetDecimal());
        // 32 triệu chịu thuế, trừ bảo hiểm 3,36 triệu và 15,5 triệu bản thân, còn 13,14 triệu: 10 triệu × 5% + 3,14 triệu × 10%
        Assert.Equal(814_000m, item.GetProperty("pitAmount").GetDecimal());
    }

    [Fact]
    public async Task Lương_sản_phẩm_và_hoa_hồng_vào_bảng_lương_gửi_lại_không_cộng_đôi()
    {
        var person = await PersonAsync(2026, 8, 0);
        var admin = await api.LoginAsync();
        string rate = People.Code("SP");
        await admin.PostJsonAsync("/api/v1/piecework/save-rate", new { code = rate, name = "Áo sơ mi", unit = "cái", unitPrice = 12_500 });
        var wrong = await admin.PostAsJsonAsync("/api/v1/piecework/add", new[] { new { employeeCode = "KHONGCO", workDate = "2026-08-03", rateCode = rate, quantity = 1 } });
        Assert.Contains("Dòng 1", await wrong.Content.ReadAsStringAsync());
        await admin.PostJsonAsync("/api/v1/piecework/add", new[]
        {
            new { employeeCode = person.Code, workDate = "2026-08-03", rateCode = rate, quantity = 400m },
            new { employeeCode = person.Code.ToLowerInvariant(), workDate = "2026-08-04", rateCode = rate, quantity = 200.5m },
        });
        for (int i = 0; i < 2; i++)
        {
            var sent = await admin.PostJsonAsync("/api/v1/piecework/import-commissions", new
            {
                year = 2026,
                month = 8,
                rows = new[] { new { employeeCode = person.Code, baseAmount = 100_000_000, amount = 3_000_000 }, new { employeeCode = "LA", baseAmount = 0, amount = 1 } },
            });
            Assert.Equal("LA", sent.GetProperty("unmatched")[0].GetString());
        }

        var item = (await admin.PostJsonAsync("/api/v1/salary/preview-run", new { year = 2026, month = 8, person.CompanyId })).GetProperty("items")[0];
        Assert.Equal(7_506_250m, Lines(item, "PIECE_WORK").Single().GetProperty("amount").GetDecimal());
        Assert.Equal(3_000_000m, Lines(item, "COMMISSION").Single().GetProperty("amount").GetDecimal());

        await admin.PostJsonAsync("/api/v1/salary/run", new { year = 2026, month = 8, person.CompanyId });
        await api.WithDbAsync(async db => await db.SalaryEntities.Where(x => x.EmployeeId == person.EmployeeId).ExecuteUpdateAsync(x => x.SetProperty(s => s.Status, SalaryStatus.Approved)));
        var locked = await admin.PostAsJsonAsync("/api/v1/piecework/add", new[] { new { employeeCode = person.Code, workDate = "2026-08-05", rateCode = rate, quantity = 1 } });
        Assert.Contains("đã duyệt", await locked.Content.ReadAsStringAsync());
    }
}
