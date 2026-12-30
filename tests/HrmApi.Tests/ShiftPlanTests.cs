using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Application.Common.Helpers;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Organization;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class ShiftPlanTests(ApiFactory api)
{
    private static DateOnly NextMonday()
    {
        DateOnly today = BusinessDateHelper.Today();
        return today.AddDays((((int)DayOfWeek.Monday - (int)today.DayOfWeek + 6) % 7) + 1);
    }

    private async Task<(Guid CompanyId, Guid DepartmentId, Guid Morning, Guid Night)> PlaceAsync()
    {
        Guid companyId = await api.CompanyAsync();
        return await api.WithDbAsync(async db =>
        {
            DepartmentEntity department = new() { Code = People.Code("PB"), Name = "Cửa hàng", CompanyId = companyId };
            ShiftMasterEntity morning = new() { Code = People.Code("S"), Name = "Ca sáng", CompanyId = companyId, StartTime = new TimeSpan(6, 0, 0), EndTime = new TimeSpan(14, 0, 0) };
            ShiftMasterEntity night = new() { Code = People.Code("D"), Name = "Ca đêm", CompanyId = companyId, StartTime = new TimeSpan(22, 0, 0), EndTime = new TimeSpan(6, 0, 0), IsOvernight = true };
            db.AddRange(department, morning, night);
            await db.SaveChangesAsync();
            return (companyId, department.Id, morning.Id, night.Id);
        });
    }

    private Task ScheduleAsync(Guid employeeId, DateOnly date, Guid shiftId) => api.WithDbAsync(db =>
    {
        db.Add(new WorkScheduledEmployeeEntity { EmployeeId = employeeId, WorkDate = date, ShiftMasterId = shiftId });
        return db.SaveChangesAsync();
    });

    private Task<Guid?> ShiftOfAsync(Guid employeeId, DateOnly date) => api.WithDbAsync(db =>
        db.WorkScheduledEmployeeEntities.Where(x => !x.IsDeleted && x.EmployeeId == employeeId && x.WorkDate == date).Select(x => x.ShiftMasterId).SingleOrDefaultAsync());

    [Fact]
    public async Task Xếp_ca_ưu_tiên_người_đăng_ký_và_giữ_giờ_nghỉ()
    {
        var place = await PlaceAsync();
        DateOnly monday = NextMonday();
        void InShop(EmployeeEntity x) => x.DepartmentId = place.DepartmentId;
        var a = await api.EmployeeAsync(place.CompanyId, configure: InShop);
        var b = await api.EmployeeAsync(place.CompanyId, configure: InShop);
        var registered = await api.LoginAsync(b.Username, ApiFactory.UserPassword);
        Assert.Equal(1, (await registered.PostJsonAsync("/api/v1/shift-plan/register", new { shiftMasterId = place.Night, dates = new[] { monday } })).GetInt32());

        var admin = await api.LoginAsync();
        await admin.PostJsonAsync("/api/v1/shift-plan/save-demand", new { shiftMasterId = place.Night, place.DepartmentId, counts = new[] { 1, 0, 0, 0, 0, 0, 0 } });
        await admin.PostJsonAsync("/api/v1/shift-plan/save-demand", new { shiftMasterId = place.Morning, place.DepartmentId, counts = new[] { 0, 2, 0, 0, 0, 0, 0 } });
        object Request(bool save) => new { from = monday, to = monday.AddDays(6), place.DepartmentId, save };
        var preview = await admin.PostJsonAsync("/api/v1/shift-plan/run", Request(false));
        Assert.Equal(2, preview.GetProperty("rows").GetArrayLength());
        Assert.Null(await ShiftOfAsync(b.Id, monday));

        await admin.PostJsonAsync("/api/v1/shift-plan/run", Request(true));
        Assert.Equal(place.Night, await ShiftOfAsync(b.Id, monday));
        // Người vừa làm ca đêm không được xếp ca sáng hôm sau, nên còn thiếu một người
        Assert.Null(await ShiftOfAsync(b.Id, monday.AddDays(1)));
        Assert.Equal(place.Morning, await ShiftOfAsync(a.Id, monday.AddDays(1)));
        Assert.Equal(1, preview.GetProperty("gaps").EnumerateArray().Single().GetProperty("filled").GetInt32());

        var again = await admin.PostJsonAsync("/api/v1/shift-plan/run", Request(true));
        Assert.Equal(0, again.GetProperty("rows").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await registered.PostAsJsonAsync("/api/v1/shift-plan/run", Request(true))).StatusCode);
    }

    [Fact]
    public async Task Đổi_ca_cần_đồng_nghiệp_đồng_ý_rồi_quản_lý_duyệt()
    {
        var place = await PlaceAsync();
        DateOnly day = NextMonday();
        void InShop(EmployeeEntity x) => x.DepartmentId = place.DepartmentId;
        var a = await api.EmployeeAsync(place.CompanyId, configure: InShop);
        var b = await api.EmployeeAsync(place.CompanyId, configure: InShop);
        var manager = await api.EmployeeAsync(place.CompanyId, "MANAGER", InShop);
        var stranger = await api.EmployeeAsync(place.CompanyId, "MANAGER");
        await ScheduleAsync(a.Id, day, place.Morning);
        await ScheduleAsync(b.Id, day, place.Night);
        var asA = await api.LoginAsync(a.Username, ApiFactory.UserPassword);
        var asB = await api.LoginAsync(b.Username, ApiFactory.UserPassword);
        var asManager = await api.LoginAsync(manager.Username, ApiFactory.UserPassword);
        Guid id = (await asA.PostJsonAsync("/api/v1/shift-swap/create", new { workDate = day, peerEmployeeId = b.Id, peerWorkDate = day, reason = "Bận việc nhà" })).GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await asManager.PostAsJsonAsync("/api/v1/shift-swap/review", new { id, approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await asA.PostAsJsonAsync("/api/v1/shift-swap/respond", new { id, accept = true })).StatusCode);
        await asB.PostJsonAsync("/api/v1/shift-swap/respond", new { id, accept = true });

        var asStranger = await api.LoginAsync(stranger.Username, ApiFactory.UserPassword);
        foreach (HttpClient client in new[] { asA, asB, asStranger })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/shift-swap/review", new { id, approve = true })).StatusCode);
        }

        // Hộp duyệt trên ứng dụng có cả đơn không đi theo quy trình
        JsonElement waiting = (await asManager.PostJsonAsync("/api/v1/mobile/workflow/approvals", new { pageIndex = 1, pageSize = 50 })).GetProperty("items").EnumerateArray().Single();
        string approvalId = waiting.GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.Forbidden, (await asStranger.PostAsJsonAsync("/api/v1/mobile/workflow/decide", new { id = approvalId, approve = true })).StatusCode);
        await asManager.PostJsonAsync("/api/v1/mobile/workflow/decide", new { id = approvalId, approve = true });
        Assert.Equal(place.Night, await ShiftOfAsync(a.Id, day));
        Assert.Equal(place.Morning, await ShiftOfAsync(b.Id, day));
    }

    [Fact]
    public async Task Nhờ_làm_thay_thì_người_nhờ_hết_ca_và_không_giao_cho_người_vừa_làm_đêm()
    {
        var place = await PlaceAsync();
        DateOnly day = NextMonday();
        var a = await api.EmployeeAsync(place.CompanyId);
        var b = await api.EmployeeAsync(place.CompanyId);
        var tired = await api.EmployeeAsync(place.CompanyId);
        await ScheduleAsync(a.Id, day, place.Morning);
        await ScheduleAsync(tired.Id, day.AddDays(-1), place.Night);
        var asA = await api.LoginAsync(a.Username, ApiFactory.UserPassword);
        Assert.Equal(HttpStatusCode.BadRequest, (await asA.PostAsJsonAsync("/api/v1/shift-swap/create", new { workDate = day, peerEmployeeId = tired.Id, reason = "Bận" })).StatusCode);
        Guid id = (await asA.PostJsonAsync("/api/v1/shift-swap/create", new { workDate = day, peerEmployeeId = b.Id, reason = "Bận" })).GetGuid();
        await (await api.LoginAsync(b.Username, ApiFactory.UserPassword)).PostJsonAsync("/api/v1/shift-swap/respond", new { id, accept = true });
        await (await api.LoginAsync()).PostJsonAsync("/api/v1/shift-swap/review", new { id, approve = true });
        Assert.Null(await ShiftOfAsync(a.Id, day));
        Assert.Equal(place.Morning, await ShiftOfAsync(b.Id, day));
    }

    [Fact]
    public async Task Phát_hiện_vị_trí_giả_và_một_điện_thoại_chấm_cho_hai_người()
    {
        var place = await PlaceAsync();
        await api.WithDbAsync(db => db.CompanyEntities.Where(x => x.Id == place.CompanyId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Latitude, 10.0).SetProperty(x => x.Longitude, 106.0)));
        var a = await api.EmployeeAsync(place.CompanyId);
        var b = await api.EmployeeAsync(place.CompanyId);
        await ScheduleAsync(a.Id, BusinessDateHelper.Today(), place.Morning);
        await ScheduleAsync(b.Id, BusinessDateHelper.Today(), place.Morning);
        const string url = "/api/v1/mobile/timekeeping/check-in";
        string deviceId = Guid.NewGuid().ToString();
        var asA = await api.LoginAsync(a.Username, ApiFactory.UserPassword);
        var asB = await api.LoginAsync(b.Username, ApiFactory.UserPassword);

        var blocked = await asA.PostAsJsonAsync(url, new { latitude = 10.0, longitude = 106.0, deviceId, isMocked = true });
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        Assert.Contains("vị trí giả", await blocked.Content.ReadAsStringAsync());
        await asA.PostJsonAsync(url, new { latitude = 10.0, longitude = 106.0, deviceId, deviceName = "Pixel" });
        await asB.PostJsonAsync(url, new { latitude = 10.0, longitude = 106.0, deviceId, deviceName = "Pixel" });

        var admin = await api.LoginAsync();
        var rows = (await admin.PostJsonAsync("/api/v1/punch-alert/pagination", new { pageIndex = 1, pageSize = 50, employeeId = a.Id })).GetProperty("items");
        Assert.Equal("MOCKED_LOCATION", rows.EnumerateArray().Single().GetProperty("kind").GetString());
        rows = (await admin.PostJsonAsync("/api/v1/punch-alert/pagination", new { pageIndex = 1, pageSize = 50, employeeId = b.Id })).GetProperty("items");
        JsonElement shared = rows.EnumerateArray().Single();
        Assert.Equal("SHARED_DEVICE", shared.GetProperty("kind").GetString());
        await admin.PostJsonAsync("/api/v1/punch-alert/review", new { id = shared.GetProperty("id").GetGuid(), confirmed = true, note = "Chấm hộ" });
        Assert.Equal(HttpStatusCode.Forbidden, (await asA.PostAsJsonAsync("/api/v1/punch-alert/pagination", new { pageIndex = 1 })).StatusCode);
    }

    [Fact]
    public async Task Công_tác_phí_duyệt_xong_vào_bảng_lương_và_không_trả_hai_lần()
    {
        Guid companyId = await api.CompanyAsync();
        DateOnly today = BusinessDateHelper.Today();
        var person = await api.EmployeeAsync(companyId);
        await api.WithDbAsync(db =>
        {
            db.AddRange(
                new SalaryConfigEntity { Code = People.Code("SC"), Name = "Chuẩn", CompanyId = companyId, StandardWorkingDays = 26 },
                new TimekeepingSummaryEntity { EmployeeId = person.Id, CompanyId = companyId, Year = today.Year, Month = today.Month, WorkingDays = 26, PaidDays = 26 },
                new EmployeeSalaryHistoryEntity { EmployeeId = person.Id, NewBasicSalary = 20_000_000m, EffectiveDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
            return db.SaveChangesAsync();
        });
        var me = await api.LoginAsync(person.Username, ApiFactory.UserPassword);
        var admin = await api.LoginAsync();
        async Task<Guid> Claim(decimal amount) => (await me.PostJsonAsync("/api/v1/expense/save", new
        {
            title = "Đi Đà Nẵng",
            isTrip = true,
            destination = "Đà Nẵng",
            fromDate = today,
            toDate = today,
            submit = true,
            items = new[] { new { category = "HOTEL", spentOn = today, amount, invoiceNumber = "0001" } },
        })).GetGuid();

        await admin.PostJsonAsync("/api/v1/expense/save-limit", new { category = "HOTEL", maxPerDay = 1_000_000 });
        Guid first = await Claim(1_500_000m), second = await Claim(1_500_000m);
        var detail = await admin.PostJsonAsync("/api/v1/expense/detail", new { id = first });
        // Vượt định mức, thiếu ảnh, trùng số hóa đơn
        Assert.Equal(3, detail.GetProperty("items")[0].GetProperty("warnings").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await me.PostAsJsonAsync("/api/v1/expense/review", new { id = first, approve = true })).StatusCode);
        await admin.PostJsonAsync("/api/v1/expense/review", new { id = first, approve = true, approvedAmount = 1_000_000 });
        await admin.PostJsonAsync("/api/v1/expense/review", new { id = second, approve = true });

        object period = new { year = today.Year, month = today.Month, companyId };
        var item = (await admin.PostJsonAsync("/api/v1/salary/preview-run", period)).GetProperty("items")[0];
        JsonElement[] lines = [.. item.GetProperty("lineItems").EnumerateArray().Where(x => x.GetProperty("itemCode").GetString() == "EXPENSE")];
        Assert.Equal(2_500_000m, lines.Sum(x => x.GetProperty("amount").GetDecimal()));
        // 20 triệu trừ 2,1 triệu bảo hiểm và 15,5 triệu bản thân còn 2,4 triệu × 5%, tiền hoàn không bị tính thuế
        Assert.Equal(120_000m, item.GetProperty("pitAmount").GetDecimal());

        await admin.PostJsonAsync("/api/v1/salary/run", period);
        await admin.PostJsonAsync("/api/v1/expense/pay", new { id = second });
        object finalize = new { year = today.Year, month = today.Month, companyId, ignoreIssues = true };
        var stale = await admin.PostAsJsonAsync("/api/v1/salary/finalize-period", finalize);
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        Assert.Contains("chạy lại lương", await stale.Content.ReadAsStringAsync());

        await admin.PostJsonAsync("/api/v1/salary/run", period);
        await admin.PostJsonAsync("/api/v1/salary/finalize-period", finalize);
        Assert.Equal(["PAID", "PAID"], await api.WithDbAsync(db => db.ExpenseClaimEntities.Where(x => x.EmployeeId == person.Id).Select(x => x.Status).ToListAsync()));
    }
}
