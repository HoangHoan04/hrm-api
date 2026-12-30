using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using HrmApi.Infrastructure.Services.Messaging;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class PayslipTests(ApiFactory api)
{
    private const int Year = 2027;
    private const int Month = 2;

    private Task<Guid> SalaryAsync(Guid companyId, Guid employeeId, decimal net, string status = SalaryStatus.Approved, int month = Month) => api.WithDbAsync(async db =>
    {
        SalaryEntity salary = new()
        {
            EmployeeId = employeeId,
            CompanyId = companyId,
            Year = Year,
            Month = month,
            PeriodCode = $"{Year}-{month:D2}",
            Status = status,
            StandardWorkingDays = 26,
            ActualWorkingDays = 25.5m,
            BasicSalary = net + 1_000_000,
            InsuranceSalary = net + 1_000_000,
            GrossSalary = net + 1_000_000,
            TotalDeduction = 1_000_000,
            NetSalary = net,
            LineItems =
            [
                new() { ItemType = SalaryItemType.Income, ItemCode = SalaryItemCode.Basic, ItemName = "Lương cơ bản (theo công)", Amount = net + 1_000_000, DisplayOrder = 1, Note = "25,5/26 ngày" },
                new() { ItemType = SalaryItemType.Deduction, ItemCode = SalaryItemCode.Bhxh, ItemName = "BHXH", Amount = 1_000_000, DisplayOrder = 100 },
            ],
        };
        db.Add(salary);
        await db.SaveChangesAsync();
        return salary.Id;
    });

    [Fact]
    public async Task Nhân_viên_không_xem_được_lương_của_người_khác()
    {
        var companyId = await api.CompanyAsync();
        var me = await api.EmployeeAsync(companyId);
        var other = await api.EmployeeAsync(companyId);
        var mine = await SalaryAsync(companyId, me.Id, 10_000_000);
        var theirs = await SalaryAsync(companyId, other.Id, 20_000_000);
        var client = await api.LoginAsync(me.Username, ApiFactory.UserPassword);

        var page = await client.PostJsonAsync("/api/v1/salary/pagination", new { pageIndex = 1, pageSize = 50, companyId });
        Assert.Equal(mine, Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/v1/salary/detail", new { id = theirs })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/v1/salary/payslip-pdf", new { id = theirs })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/salary/payslip-html?id={theirs}")).StatusCode);
        Assert.False((await client.PostAsJsonAsync("/api/v1/mobile/salary/payslip-link", new { id = theirs })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/notifications/broadcast", new { title = "x", content = "y" })).StatusCode);

        var csv = await (await client.PostAsJsonAsync("/api/v1/salary/export-bank-file", new { periodYear = Year, periodMonth = Month, companyId })).Content.ReadAsStringAsync();
        Assert.DoesNotContain("20000000", csv);
    }

    [Fact]
    public async Task Quản_lý_chỉ_xem_công_của_cấp_dưới()
    {
        var companyId = await api.CompanyAsync();
        var manager = await api.EmployeeAsync(companyId, "MANAGER");
        var report = await api.EmployeeAsync(companyId, configure: x => x.DirectManagerId = manager.Id);
        var stranger = await api.EmployeeAsync(companyId);
        await api.WithDbAsync(async db =>
        {
            db.AddRange(
                new TimekeepingEntity { EmployeeId = report.Id, CompanyId = companyId, WorkDate = new(Year, Month, 1) },
                new TimekeepingEntity { EmployeeId = stranger.Id, CompanyId = companyId, WorkDate = new(Year, Month, 1) });
            return await db.SaveChangesAsync();
        });
        var client = await api.LoginAsync(manager.Username, ApiFactory.UserPassword);

        var page = await client.PostJsonAsync("/api/v1/timekeeping/pagination", new { pageIndex = 1, pageSize = 50, companyId });
        Assert.Equal(report.Id, Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("employeeId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/v1/employee/detail", new { id = stranger.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/employee/detail", new { id = report.Id })).StatusCode);
    }

    [Fact]
    public async Task Tải_phiếu_lương_PDF_bằng_địa_chỉ_ngắn_hạn()
    {
        var companyId = await api.CompanyAsync(x => (x.Address, x.TaxCode) = ("1 Đường Thử, Phường Thử", "0100000000"));
        var me = await api.EmployeeAsync(companyId);
        var salaryId = await SalaryAsync(companyId, me.Id, 12_345_678);
        var client = await api.LoginAsync(me.Username, ApiFactory.UserPassword);

        var link = await client.PostJsonAsync("/api/v1/mobile/salary/payslip-link", new { id = salaryId });
        var anonymous = api.CreateClient();
        var response = await anonymous.GetAsync("/api/v1" + link.GetProperty("path").GetString());
        var content = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(content[..8]));
        if (Environment.GetEnvironmentVariable("PAYSLIP_OUT") is { Length: > 0 } path)
        {
            await File.WriteAllBytesAsync(path, content);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/v1/payslip-file/khong-dung")).StatusCode);
    }

    [Fact]
    public async Task Gửi_phiếu_lương_qua_email_một_lần_cho_mỗi_người()
    {
        var companyId = await api.CompanyAsync();
        var withEmail = await api.EmployeeAsync(companyId, configure: x => x.CompanyEmail = "nv@example.com");
        var withoutEmail = await api.EmployeeAsync(companyId);
        var salaryId = await SalaryAsync(companyId, withEmail.Id, 10_000_000);
        await SalaryAsync(companyId, withoutEmail.Id, 10_000_000);
        var admin = await api.LoginAsync();

        var first = await admin.PostJsonAsync("/api/v1/salary/send-payslips", new { year = Year, month = Month, companyId });
        Assert.Equal(1, first.GetProperty("queued").GetInt32());
        Assert.Equal(1, first.GetProperty("missingEmail").GetArrayLength());
        var second = await admin.PostJsonAsync("/api/v1/salary/send-payslips", new { year = Year, month = Month, companyId });
        Assert.Equal(0, second.GetProperty("queued").GetInt32());

        var message = await api.WithDbAsync(db => db.OutboxMessageEntities.SingleAsync(x => x.PayslipSalaryId == salaryId));
        Assert.Equal("nv@example.com", message.Recipient);
        Assert.DoesNotContain("10.000.000", message.Body);
    }

    [Fact]
    public async Task Nhân_viên_hỏi_về_một_dòng_lương_và_nhân_sự_trả_lời()
    {
        var companyId = await api.CompanyAsync();
        var me = await api.EmployeeAsync(companyId);
        var other = await api.EmployeeAsync(companyId);
        var hr = await api.EmployeeAsync(companyId, "HR");
        var salaryId = await SalaryAsync(companyId, me.Id, 10_000_000);
        var lineId = await api.WithDbAsync(db => db.SalaryLineItemEntities.Where(x => x.SalaryId == salaryId && x.ItemCode == SalaryItemCode.Bhxh).Select(x => x.Id).SingleAsync());
        var client = await api.LoginAsync(me.Username, ApiFactory.UserPassword);
        var hrClient = await api.LoginAsync(hr.Username, ApiFactory.UserPassword);
        var stranger = await api.LoginAsync(other.Username, ApiFactory.UserPassword);

        var inquiry = await client.PostJsonAsync("/api/v1/mobile/salary-inquiry/create", new { salaryId, lineItemId = lineId, content = "Sao tháng này trừ nhiều hơn?" });
        var id = inquiry.GetProperty("id").GetGuid();
        Assert.Equal("BHXH", inquiry.GetProperty("itemName").GetString());
        Assert.False((await client.PostAsJsonAsync("/api/v1/mobile/salary-inquiry/create", new { salaryId, lineItemId = lineId, content = "Hỏi lại" })).IsSuccessStatusCode);
        Assert.False((await stranger.PostAsJsonAsync("/api/v1/mobile/salary-inquiry/create", new { salaryId, content = "Của người khác" })).IsSuccessStatusCode);
        Assert.False((await stranger.PostAsJsonAsync("/api/v1/mobile/salary-inquiry/detail", new { id })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/salary-inquiry/reply", new { id, content = "Tự trả lời" })).StatusCode);

        var list = await hrClient.PostJsonAsync("/api/v1/salary-inquiry/pagination", new { pageIndex = 1, pageSize = 20, companyId, status = "OPEN" });
        Assert.Equal(id, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var replied = await hrClient.PostJsonAsync("/api/v1/salary-inquiry/reply", new { id, content = "Vì lương đóng bảo hiểm tăng." });
        Assert.Equal("ANSWERED", replied.GetProperty("status").GetString());
        Assert.True(await api.WithDbAsync(db => db.NotificationEntities.AnyAsync(x => x.EmployeeId == me.Id && x.TargetId == id)));

        var mine = await client.PostJsonAsync("/api/v1/mobile/salary-inquiry/my-list", new { salaryId });
        Assert.Equal([true, false], mine[0].GetProperty("messages").EnumerateArray().Select(x => x.GetProperty("fromEmployee").GetBoolean()));
        Assert.Equal("OPEN", (await client.PostJsonAsync("/api/v1/mobile/salary-inquiry/reply", new { id, content = "Tăng từ khi nào?" })).GetProperty("status").GetString());
        Assert.Equal("RESOLVED", (await client.PostJsonAsync("/api/v1/mobile/salary-inquiry/resolve", new { id })).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Rà_kỳ_lương_báo_bất_thường_và_chặn_chốt_khi_còn_lỗi()
    {
        var companyId = await api.CompanyAsync();
        var (raised, _) = await api.EmployeeAsync(companyId, configure: x => x.BankAccountNumber = "001");
        var (slipped, _) = await api.EmployeeAsync(companyId, configure: x => x.BankAccountNumber = "002");
        var (forgotten, _) = await api.EmployeeAsync(companyId, configure: x => x.BankAccountNumber = "003");
        await SalaryAsync(companyId, raised, 10_000_000, SalaryStatus.Paid, Month - 1);
        await SalaryAsync(companyId, slipped, 10_000_000, SalaryStatus.Paid, Month - 1);
        await SalaryAsync(companyId, raised, 15_000_000, SalaryStatus.Draft);
        await SalaryAsync(companyId, slipped, 10_500_000, SalaryStatus.Draft);
        await api.WithDbAsync(async db =>
        {
            db.AddRange(
                new DeductionSlipEntity { EmployeeId = slipped, Amount = 200_000, ApplyYear = Year, ApplyMonth = Month, Status = SlipStatus.Approved },
                new TimekeepingSummaryEntity { EmployeeId = forgotten, CompanyId = companyId, Year = Year, Month = Month, PaidDays = 20, CreatedAt = DateTime.UtcNow.AddDays(-1) });
            return await db.SaveChangesAsync();
        });
        var admin = await api.LoginAsync();

        var review = await admin.PostJsonAsync("/api/v1/salary/review-period", new { year = Year, month = Month, companyId });
        var issues = review.GetProperty("issues").EnumerateArray()
            .Select(x => (x.GetProperty("code").GetString(), x.GetProperty("severity").GetString(), x.GetProperty("employeeId").GetGuid())).ToList();
        Assert.Contains(("NET_CHANGED", "WARNING", raised), issues);
        Assert.DoesNotContain(issues, x => x.Item1 == "NET_CHANGED" && x.Item3 == slipped);
        Assert.Contains(("SLIP_NOT_INCLUDED", "ERROR", slipped), issues);
        Assert.Contains(("MISSING_PAYSLIP", "ERROR", forgotten), issues);
        Assert.Equal(20_000_000, review.GetProperty("previous").GetProperty("net").GetDecimal());
        Assert.Equal(25_500_000, review.GetProperty("current").GetProperty("net").GetDecimal());
        var top = review.GetProperty("employees")[0];
        Assert.Equal((raised, 50m), (top.GetProperty("employeeId").GetGuid(), top.GetProperty("differencePercent").GetDecimal()));

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/salary/finalize-period", new { year = Year, month = Month, companyId })).StatusCode);
        Assert.Equal(2, (await admin.PostJsonAsync("/api/v1/salary/finalize-period", new { year = Year, month = Month, companyId, ignoreIssues = true })).GetInt32());
    }

    [Fact]
    public async Task Phiếu_đã_hủy_được_tính_lại_khi_chạy_lương()
    {
        var companyId = await api.CompanyAsync();
        var (employeeId, _) = await api.EmployeeAsync(companyId);
        var salaryId = await SalaryAsync(companyId, employeeId, 1_000_000, SalaryStatus.Cancelled);
        await api.WithDbAsync(async db =>
        {
            db.AddRange(
                new EmployeeSalaryHistoryEntity { EmployeeId = employeeId, NewBasicSalary = 13_000_000, EffectiveDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
                new TimekeepingSummaryEntity { EmployeeId = employeeId, CompanyId = companyId, Year = Year, Month = Month, PaidDays = 26 });
            return await db.SaveChangesAsync();
        });
        var admin = await api.LoginAsync();
        var run = await admin.PostJsonAsync("/api/v1/salary/run", new { year = Year, month = Month, companyId });
        Assert.Equal(1, run.GetProperty("createdOrUpdated").GetInt32());
        var salary = await admin.PostJsonAsync("/api/v1/salary/detail", new { id = salaryId });
        Assert.Equal((SalaryStatus.Draft, 13_000_000m), (salary.GetProperty("status").GetString(), salary.GetProperty("grossSalary").GetDecimal()));
    }
}
