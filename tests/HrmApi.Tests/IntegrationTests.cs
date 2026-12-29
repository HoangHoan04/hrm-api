using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Notification;
using HrmApi.Domain.Entities.Organization;
using HrmApi.Domain.Entities.Permission;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using HrmApi.Infrastructure.Services.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class IntegrationTests(ApiFactory api)
{
    private static object Page(string? search = null) => new { pageIndex = 1, pageSize = 50, search };

    private Task<EmployeeEntity> CreateEmployeeAsync(Guid? companyId = null, string phone = "0912345678", Guid? userId = null) => api.WithDbAsync(async db =>
    {
        EmployeeEntity employee = new()
        {
            Code = $"NV{Guid.NewGuid():N}"[..10],
            LastName = "Nguyễn",
            FirstName = "An",
            FullName = "Nguyễn An",
            Phone = phone,
            CompanyEmail = $"{Guid.NewGuid():N}@congty.vn",
            CompanyId = companyId,
            UserId = userId,
        };
        db.EmployeeEntities.Add(employee);
        await db.SaveChangesAsync();
        return employee;
    });

    private Task<Guid> CreateCompanyAsync() => api.WithDbAsync(async db =>
    {
        CompanyEntity company = new() { Code = $"CT{Guid.NewGuid():N}"[..10], Name = "Công ty thử" };
        db.CompanyEntities.Add(company);
        await db.SaveChangesAsync();
        return company.Id;
    });

    private async Task NotifyAsync(EmployeeEntity employee, string type)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INotificationService>()
            .CreateNotifyForEmployeeAsync(employee.Id, "Tiêu đề <b>", "Nội dung", type, NotificationSeverity.Info);
    }

    [Fact]
    public async Task Webhook_ky_noi_dung_thu_lai_khi_loi_va_khong_lo_khoa()
    {
        var admin = await api.LoginAsync();
        var id = (await admin.PostJsonAsync("/api/v1/webhook-subscription/create",
            new { name = "CRM", url = "https://crm.congty.vn/hook", eventTypes = "employee.created", secret = "khoa-ky-webhook-1234" })).GetGuid();
        var detail = await admin.PostJsonAsync("/api/v1/webhook-subscription/detail", new { id });
        Assert.Equal("********1234", detail.GetProperty("secret").GetString());
        await admin.PostJsonAsync("/api/v1/webhook-subscription/update",
            new { id, name = "CRM", url = "https://crm.congty.vn/hook", eventTypes = "EMPLOYEE.CREATED", secret = "********1234", isActive = true });
        Assert.StartsWith("enc1:", await api.WithDbAsync(db => db.WebhookSubscriptionEntities.Where(x => x.Id == id).Select(x => x.Secret).FirstAsync()));

        api.Internet.WebhookStatus = HttpStatusCode.InternalServerError;
        await admin.PostJsonAsync("/api/v1/webhook-subscription/send-test", new { id });
        await api.DispatchAsync();
        var failed = await api.WithDbAsync(db => db.OutboxMessageEntities.AsNoTracking().FirstAsync(x => x.WebhookSubscriptionId == id));
        Assert.Equal((OutboxStatus.Pending, 1), (failed.Status, failed.Attempts));
        Assert.Contains("500", failed.LastError);
        Assert.True(failed.NextAttemptAt > DateTime.UtcNow);

        api.Internet.WebhookStatus = HttpStatusCode.OK;
        await api.WithDbAsync(db => db.OutboxMessageEntities.Where(x => x.Id == failed.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.NextAttemptAt, DateTime.UtcNow)));
        await api.DispatchAsync();
        var sent = api.Internet.SentTo("crm.congty.vn").Last();
        var signature = sent.Headers["X-Webhook-Signature"].Split(',');
        Assert.Equal("v1=" + OutboxDispatcher.Sign("khoa-ky-webhook-1234", long.Parse(signature[0][2..]), sent.Body), signature[1]);

        var log = await admin.PostJsonAsync("/api/v1/integrations/outbox/pagination", new { pageIndex = 1, pageSize = 10, webhookSubscriptionId = id });
        Assert.Equal("SENT", log.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/webhook-subscription/create",
            new { name = "x", url = "https://a.vn", eventTypes = "KHONG.CO" })).StatusCode);
    }

    [Fact]
    public async Task Thong_bao_gui_dung_kenh_theo_mau_va_cai_dat_nguoi_nhan()
    {
        var admin = await api.LoginAsync();
        await admin.PostJsonAsync("/api/v1/sms-gateway-config/create", new { provider = "esms", apiKey = "khoa", secretKey = "bi-mat-sms", senderId = "THOHO" });
        await admin.PostJsonAsync("/api/v1/zalo-oa-config/create", new { oaId = "oa", appId = "app", secretKey = "bi-mat-zalo", refreshToken = "refresh-cu" });
        await admin.PostJsonAsync("/api/v1/notification-template/create", new { code = "PERFORMANCE", channel = "SMS", body = "{{employeeName}}: {{content}}" });
        await admin.PostJsonAsync("/api/v1/notification-template/create",
            new { code = "PERFORMANCE", channel = "ZALO", externalTemplateId = "123", body = "{\"ten\": \"{{employeeName}}\"}" });
        var userId = Guid.NewGuid();
        var employee = await CreateEmployeeAsync(phone: "0912 000 111", userId: userId);
        await api.WithDbAsync(async db =>
        {
            db.DeviceTokenEntities.Add(new DeviceTokenEntity { UserId = userId, Token = $"ExponentPushToken[{userId:N}]" });
            return await db.SaveChangesAsync();
        });

        await NotifyAsync(employee, NotificationType.Performance);
        await api.DispatchAsync();

        var sms = JsonDocument.Parse(api.Internet.SentTo("rest.esms.vn").Last().Body).RootElement;
        Assert.Equal("84912000111", sms.GetProperty("Phone").GetString());
        Assert.Equal("Nguyễn An: Nội dung", sms.GetProperty("Content").GetString());
        Assert.Equal("bi-mat-sms", sms.GetProperty("SecretKey").GetString());
        Assert.Equal("1", sms.GetProperty("IsUnicode").GetString());

        var zalo = api.Internet.SentTo("business.openapi.zalo.me").Last();
        Assert.Equal("zalo-moi", zalo.Headers["access_token"]);
        Assert.Equal("Nguyễn An", JsonDocument.Parse(zalo.Body).RootElement.GetProperty("template_data").GetProperty("ten").GetString());
        Assert.Contains($"ExponentPushToken[{userId:N}]", api.Internet.SentTo("exp.host").Last().Body);

        var before = api.Internet.Requests.Count;
        await api.WithDbAsync(async db =>
        {
            db.NotificationSettingEntities.Add(new NotificationSettingEntity { UserId = userId, PushEnabled = false });
            return await db.SaveChangesAsync();
        });
        await NotifyAsync(employee, NotificationType.System);
        await api.DispatchAsync();
        Assert.Equal(before, api.Internet.Requests.Count);
    }

    [Fact]
    public async Task Sms_thu_bao_loi_cua_nha_cung_cap()
    {
        var admin = await api.LoginAsync();
        var id = (await admin.PostJsonAsync("/api/v1/sms-gateway-config/create",
            new { provider = "ESMS", apiKey = "khoa", secretKey = "bi-mat-sms", senderId = "THOHO", isActive = false })).GetGuid();
        var rejected = await admin.PostAsJsonAsync("/api/v1/sms-gateway-config/send-test", new { configId = id, phoneNumber = "0900000000" });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("Lỗi thử", await rejected.Content.ReadAsStringAsync());
        Assert.Contains("sms-1", (await admin.PostJsonAsync("/api/v1/sms-gateway-config/send-test", new { configId = id, phoneNumber = "0911111111" })).GetProperty("message").GetString());
    }

    [Fact]
    public async Task Khoa_api_chi_thay_cong_ty_cua_minh_va_khong_vao_duoc_api_noi_bo()
    {
        var companyId = await CreateCompanyAsync();
        var mine = await CreateEmployeeAsync(companyId);
        var other = await CreateEmployeeAsync(await CreateCompanyAsync());
        var admin = await api.LoginAsync();
        var created = await admin.PostJsonAsync("/api/v1/api-client-key/create", new { name = "Máy chấm công", companyId });
        var key = created.GetProperty("plaintextKey").GetString()!;
        var client = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/external/employees")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Api-Key", key);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/v1/external/employees");
        Assert.Equal(mine.Code, Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/employee/pagination", Page())).StatusCode);
        await client.GetFromJsonAsync<JsonElement>("/api/v1/external/departments");
        await client.GetFromJsonAsync<JsonElement>("/api/v1/external/branches");
        await client.GetFromJsonAsync<JsonElement>("/api/v1/external/timekeeping-summaries?year=2026&month=12");

        await GiveScheduleAsync(mine, new DateOnly(2026, 12, 1));
        var rows = new[]
        {
            new { employeeCode = mine.Code, punchTime = "2026-12-01T08:05:00", type = "IN" },
            new { employeeCode = mine.Code, punchTime = "2026-12-01T06:30:00", type = "IN" },
            new { employeeCode = mine.Code, punchTime = "2026-12-01T17:30:00", type = "OUT" },
            new { employeeCode = other.Code, punchTime = "2026-12-01T08:00:00", type = "IN" },
        };
        var result = await client.PostJsonAsync("/api/v1/external/punches", rows);
        Assert.Equal((3, 1), (result.GetProperty("imported").GetInt32(), result.GetProperty("skipped").GetInt32()));
        var record = await api.WithDbAsync(db => db.TimekeepingEntities.AsNoTracking().SingleAsync(x => x.EmployeeId == mine.Id));
        Assert.Equal(new DateOnly(2026, 12, 1), record.WorkDate);
        Assert.Equal(new DateTime(2026, 11, 30, 23, 30, 0, DateTimeKind.Utc), record.CheckInAt);
        Assert.Equal(new DateTime(2026, 12, 1, 10, 30, 0, DateTimeKind.Utc), record.CheckOutAt);

        await admin.PostJsonAsync("/api/v1/api-client-key/delete", new { id = created.GetProperty("id").GetGuid() });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/external/employees")).StatusCode);
    }

    [Fact]
    public async Task Cham_cong_gui_bu_giu_dung_gio_va_gui_lai_khong_loi()
    {
        var companyId = await CreateCompanyAsync();
        await api.WithDbAsync(db => db.CompanyEntities.Where(x => x.Id == companyId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Latitude, 10.0).SetProperty(x => x.Longitude, 106.0)));
        var name = await api.CreateAccountAsync();
        var userId = await api.WithDbAsync(db => db.UserEntities.Where(x => x.Username == name).Select(x => x.Id).FirstAsync());
        var employee = await CreateEmployeeAsync(companyId, userId: userId);
        var punchedAt = DateTime.UtcNow.AddMinutes(-90);
        await GiveScheduleAsync(employee, DateOnly.FromDateTime(punchedAt.AddHours(7)));
        await api.WithDbAsync(async db =>
        {
            var roleId = await db.RoleEntities.Where(x => x.Code == "EMPLOYEE").Select(x => x.Id).FirstAsync();
            db.UserRoleEntities.Add(new UserRoleEntity { UserId = userId, EmployeeId = employee.Id, RoleId = roleId });
            return await db.SaveChangesAsync();
        });
        var client = await api.LoginAsync(name, ApiFactory.UserPassword);
        const string url = "/api/v1/mobile/timekeeping/check-in";

        await client.PostJsonAsync(url, new { latitude = 10.0, longitude = 106.0, punchedAt });
        await client.PostJsonAsync(url, new { latitude = 10.0, longitude = 106.0, punchedAt });
        var record = await api.WithDbAsync(db => db.TimekeepingEntities.AsNoTracking().SingleAsync(x => x.EmployeeId == employee.Id));
        Assert.Equal(punchedAt, record.CheckInAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Single(record.Note!.Split(';'));

        var stale = await client.PostAsJsonAsync(url, new { latitude = 10.0, longitude = 106.0, punchedAt = DateTime.UtcNow.AddHours(-30) });
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
    }

    private Task<int> GiveScheduleAsync(EmployeeEntity employee, DateOnly date) => api.WithDbAsync(async db =>
    {
        ShiftMasterEntity shift = new() { Code = $"CA{Guid.NewGuid():N}"[..10], Name = "Hành chính", StartTime = new TimeSpan(8, 0, 0), EndTime = new TimeSpan(17, 0, 0) };
        db.ShiftMasterEntities.Add(shift);
        db.WorkScheduledEmployeeEntities.Add(new WorkScheduledEmployeeEntity { EmployeeId = employee.Id, WorkDate = date, ShiftMasterId = shift.Id });
        return await db.SaveChangesAsync();
    });
}
