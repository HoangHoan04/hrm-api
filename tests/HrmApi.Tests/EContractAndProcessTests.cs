using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HrmApi.Application.Features.EContracts;
using HrmApi.Application.Features.Processes;
using HrmApi.Domain.Entities.Asset;
using HrmApi.Domain.Entities.Contract;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class EContractAndProcessTests(ApiFactory api)
{
    private const string Secret = "khoa-thong-bao-thu";

    private async Task<(Guid Contract, Guid Employee, HttpClient Admin)> DraftAsync()
    {
        var companyId = await api.CompanyAsync(x => x.LegalRepresentative = "Trần Giám Đốc");
        var employee = await api.EmployeeAsync(companyId, configure: x => { x.Email = "nv@example.com"; x.IdentityCard = "001200000001"; });
        var admin = await api.LoginAsync();
        await admin.PostJsonAsync("/api/v1/e-contract/save-config", new { name = "Nhà cung cấp thử", apiUrl = "https://econtract.test/api", apiKey = "khoa-api-thu", webhookSecret = Secret, isActive = true });
        var id = await api.WithDbAsync(async db =>
        {
            ContractEntity contract = new() { Code = People.Code("HD"), EmployeeId = employee.Id, CompanyId = companyId, StartDate = DateTime.UtcNow.Date, BasicSalary = 12_000_000, Status = ContractStatus.Draft };
            db.Add(contract);
            await db.SaveChangesAsync();
            return contract.Id;
        });
        return (id, employee.Id, admin);
    }

    private async Task<HttpResponseMessage> WebhookAsync(object body, string secret = Secret)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(body);
        using HttpRequestMessage message = new(HttpMethod.Post, "/api/v1/e-contract/webhook") { Content = new ByteArrayContent(bytes) };
        message.Headers.Add("X-Signature", Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), bytes)));
        return await api.CreateClient().SendAsync(message);
    }

    private Task<ContractEntity> ContractAsync(Guid id) => api.WithDbAsync(db => db.ContractEntities.AsNoTracking().FirstAsync(x => x.Id == id));

    [Fact]
    public async Task Gửi_ký_rồi_nhận_kết_quả_kèm_mã_định_danh()
    {
        var (id, _, admin) = await DraftAsync();
        var pdf = await admin.PostAsJsonAsync("/api/v1/e-contract/pdf", new { id });
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));

        await admin.PostJsonAsync("/api/v1/e-contract/send", new { id });
        Assert.Equal((ContractStatus.PendingSign, ESignStatus.Sent), ((await ContractAsync(id)).Status, (await ContractAsync(id)).ESignStatus));
        var sent = api.Internet.SentTo("econtract.test").Last(x => x.Body.Contains(id.ToString()));
        Assert.Equal("Bearer khoa-api-thu", sent.Headers["Authorization"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/e-contract/send", new { id })).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await WebhookAsync(new { id, status = "SIGNED" }, "sai")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(new { id, status = "SIGNED", signedAt = "2026-12-20T03:00:00Z", signedFileUrl = "https://econtract.test/f.pdf" })).StatusCode);
        // Nền tảng cấp mã sau khi ký xong, nên mã về ở thông báo sau
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(new { id, status = "SIGNED", nationalId = "A26" + "0123456789" })).StatusCode);
        var contract = await ContractAsync(id);
        Assert.Equal((ContractStatus.Active, "A260123456789", "https://econtract.test/f.pdf"), (contract.Status, contract.NationalId, contract.FileUrl));
        Assert.Equal(new DateTime(2026, 12, 20), contract.SignDate!.Value.Date);
    }

    [Fact]
    public async Task Từ_chối_ký_thì_hợp_đồng_vẫn_chờ_và_ghi_tay_được()
    {
        var (id, _, admin) = await DraftAsync();
        await admin.PostJsonAsync("/api/v1/e-contract/send", new { id });
        await admin.PostJsonAsync("/api/v1/e-contract/refresh", new { id });
        var contract = await ContractAsync(id);
        Assert.Equal((ContractStatus.PendingSign, ESignStatus.Declined), (contract.Status, contract.ESignStatus));

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/e-contract/record", new { id, nationalId = "D260123456789" })).StatusCode);
        await admin.PostJsonAsync("/api/v1/e-contract/record", new { id, nationalId = $"a26{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}" });
        Assert.Equal(ContractStatus.Active, (await ContractAsync(id)).Status);
    }

    [Fact]
    public void Mẫu_hợp_đồng_điền_đủ_và_không_chèn_được_đề_mục()
    {
        Assert.Empty(ContractDocument.UnknownFields(ContractDocument.DefaultTemplate));
        var text = ContractDocument.Fill(new ContractEntity { Code = "HD1", JobTitle = "Kế toán\n# Tiêu đề giả" });
        Assert.DoesNotContain("{{", text);
        Assert.DoesNotContain("\n# Tiêu đề giả", text);
    }

    private async Task RunAsync(DateOnly? on = null)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<EmployeeProcessService>().RunAsync(default, on);
    }

    [Fact]
    public async Task Nghỉ_việc_phải_trả_tài_sản_rồi_tài_khoản_tự_khóa()
    {
        var companyId = await api.CompanyAsync();
        var employee = await api.EmployeeAsync(companyId);
        var admin = await api.LoginAsync();
        var user = await api.LoginAsync(employee.Username, ApiFactory.UserPassword);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var assignment = await api.WithDbAsync(async db =>
        {
            AssetTypeEntity type = new() { Code = People.Code("L"), Name = "Máy tính", CompanyId = companyId };
            AssetEntity asset = new() { Code = People.Code("TS"), Name = "Laptop", CompanyId = companyId, AssetTypeId = type.Id };
            AssetAssignmentEntity item = new() { AssetId = asset.Id, EmployeeId = employee.Id, CompanyId = companyId, IssuedAt = DateTime.UtcNow };
            db.AddRange(type, asset, item);
            var person = await db.EmployeeEntities.FirstAsync(x => x.Id == employee.Id);
            person.ResignationDate = DateTime.SpecifyKind(today.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
            await db.SaveChangesAsync();
            return item.Id;
        });
        await RunAsync();
        await RunAsync();
        var page = await admin.PostJsonAsync("/api/v1/employee-process/pagination", new { employeeId = employee.Id });
        var process = Assert.Single(page.GetProperty("items").EnumerateArray());
        var detail = await admin.PostJsonAsync("/api/v1/employee-process/detail", new { id = process.GetProperty("id").GetGuid() });
        Assert.Single(detail.GetProperty("openAssets").EnumerateArray());
        var returnTask = detail.GetProperty("tasks").EnumerateArray().First(x => x.GetProperty("action").GetString() == "RETURN_ASSETS").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/v1/employee-process/complete-task", new { id = returnTask })).StatusCode);
        var early = await admin.PostAsJsonAsync("/api/v1/employee-process/complete-task", new { id = returnTask });
        Assert.Contains("Laptop", await early.Content.ReadAsStringAsync());

        await api.WithDbAsync(db => db.AssetAssignmentEntities.Where(x => x.Id == assignment).ExecuteUpdateAsync(x => x.SetProperty(a => a.ReturnedAt, DateTime.UtcNow)));
        await admin.PostJsonAsync("/api/v1/employee-process/complete-task", new { id = returnTask });
        await user.PostJsonAsync("/api/v1/employee-process/my-tasks", new { includeDone = false });
        await RunAsync(today.AddDays(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.PostAsJsonAsync("/api/v1/employee-process/my-tasks", new { includeDone = false })).StatusCode);
        detail = await admin.PostJsonAsync("/api/v1/employee-process/detail", new { id = process.GetProperty("id").GetGuid() });
        Assert.Equal("DONE", detail.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Nhận_việc_theo_mẫu_và_giao_đúng_người()
    {
        var companyId = await api.CompanyAsync();
        var admin = await api.LoginAsync();
        await admin.PostJsonAsync("/api/v1/employee-process/save-template", new
        {
            name = "Nhận việc",
            kind = "ONBOARDING",
            companyId,
            items = new object[] { new { title = "Nộp hồ sơ", assignee = "EMPLOYEE", dueOffsetDays = 3 }, new { title = "Cấp email", assignee = "HR", dueOffsetDays = -1 } },
        });
        var employee = await api.EmployeeAsync(companyId, configure: x => x.JoinDate = DateTime.UtcNow.Date);
        await RunAsync();
        var user = await api.LoginAsync(employee.Username, ApiFactory.UserPassword);
        var tasks = await user.PostJsonAsync("/api/v1/employee-process/my-tasks", new { includeDone = false });
        var task = Assert.Single(tasks.EnumerateArray());
        Assert.Equal("Nộp hồ sơ", task.GetProperty("title").GetString());
        await user.PostJsonAsync("/api/v1/employee-process/complete-task", new { id = task.GetProperty("id").GetGuid(), note = "Đã nộp" });
        Assert.Empty((await user.PostJsonAsync("/api/v1/employee-process/my-tasks", new { includeDone = false })).EnumerateArray());
    }
}
