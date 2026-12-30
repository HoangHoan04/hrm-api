using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Application.Common.Helpers;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Entities.Timekeeping;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Tests;

/// <summary>Tháng 11/2026 có 21 ngày từ thứ hai đến thứ sáu; ca 08:00 đến 17:00, nghỉ trưa 12:00 đến 13:00.</summary>
[Collection(ApiCollection.Name)]
public sealed class LeaveAndAttendanceTests(ApiFactory api)
{
    private sealed record Worker(Guid CompanyId, Guid Id, string Username, Guid AnnualId, Guid UnpaidId);

    private async Task<Worker> WorkerAsync(DateTime? joined = null, TimeSpan? start = null, TimeSpan? end = null)
    {
        var companyId = await api.CompanyAsync();
        var (id, username) = await api.EmployeeAsync(companyId, configure: x => x.JoinDate = joined ?? x.JoinDate);
        var configs = await api.WithDbAsync(async db =>
        {
            ShiftMasterEntity shift = new()
            {
                Code = People.Code("CA"),
                Name = "Hành chính",
                StartTime = start ?? new TimeSpan(8, 0, 0),
                EndTime = end ?? new TimeSpan(17, 0, 0),
                IsOvernight = end < start,
                BreakStartTime = start == null ? new TimeSpan(12, 0, 0) : null,
                BreakEndTime = start == null ? new TimeSpan(13, 0, 0) : null,
            };
            DayOffConfigEntity annual = new() { Code = People.Code("PN"), Name = "Phép năm", CompanyId = companyId, DefaultDaysPerYear = 12 };
            DayOffConfigEntity unpaid = new() { Code = People.Code("KL"), Name = "Không lương", CompanyId = companyId, IsPaid = false, DeductBalance = false };
            db.AddRange(shift, annual, unpaid,
                new EmployeeWorkPatternEntity
                {
                    EmployeeId = id,
                    ShiftMasterId = shift.Id,
                    PatternType = WorkPatternType.FIXED_WEEKLY,
                    IsActive = true,
                    EffectiveFrom = new DateOnly(2020, 1, 1),
                    WorkOnMonday = true,
                    WorkOnTuesday = true,
                    WorkOnWednesday = true,
                    WorkOnThursday = true,
                    WorkOnFriday = true,
                    WorkOnSaturday = false,
                    WorkOnSunday = false,
                },
                new EmployeeSalaryHistoryEntity { EmployeeId = id, NewBasicSalary = 16_800_000m, EffectiveDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
                new SalaryConfigEntity { Code = People.Code("SC"), Name = "21 công", CompanyId = companyId, IsActive = true, StandardWorkingDays = 21 });
            await db.SaveChangesAsync();
            return (annual.Id, unpaid.Id);
        });
        return new Worker(companyId, id, username, configs.Item1, configs.Item2);
    }

    private static DateOnly Nov(int day) => new(2026, 11, day);

    private Task PunchAsync(Worker w, DateOnly date, string from, string to) => api.WithDbAsync(async db =>
    {
        TimeSpan start = TimeSpan.Parse(from), end = TimeSpan.Parse(to);
        db.Add(new TimekeepingEntity
        {
            EmployeeId = w.Id,
            CompanyId = w.CompanyId,
            WorkDate = date,
            CheckInAt = BusinessDateHelper.ToUtc(date, start),
            CheckOutAt = BusinessDateHelper.ToUtc(date, end <= start ? end.Add(TimeSpan.FromDays(1)) : end),
            Status = AttendanceStatus.ON_TIME,
        });
        return await db.SaveChangesAsync();
    });

    /// <summary>Đơn nghỉ đã duyệt, đi qua đúng lệnh tạo và duyệt.</summary>
    private static async Task<Guid> LeaveAsync(HttpClient admin, Worker w, Guid configId, DateOnly from, DateOnly to, string session = "FULL", string? fromTime = null, string? toTime = null)
    {
        var id = (await admin.PostJsonAsync("/api/v1/register-day-off/create",
            new { employeeId = w.Id, dayOffConfigId = configId, fromDate = from, toDate = to, session, fromTime, toTime, reason = "Việc nhà" })).GetGuid();
        await admin.PostJsonAsync("/api/v1/register-day-off/approve", new { id });
        return id;
    }

    private async Task<(TimekeepingSummaryEntity Summary, JsonElement Payroll)> RunMonthAsync(HttpClient admin, Worker w)
    {
        await admin.PostJsonAsync("/api/v1/timekeeping/summarize", new { year = 2026, month = 11, companyId = w.CompanyId });
        var summary = await api.WithDbAsync(db => db.TimekeepingSummaryEntities.SingleAsync(x => x.EmployeeId == w.Id));
        var preview = await admin.PostJsonAsync("/api/v1/salary/preview-run", new { year = 2026, month = 11, companyId = w.CompanyId, computePit = false });
        return (summary, preview.GetProperty("items")[0]);
    }

    private static decimal[] Lines(JsonElement item, string code)
        => [.. item.GetProperty("lineItems").EnumerateArray().Where(x => x.GetProperty("itemCode").GetString() == code).Select(x => x.GetProperty("amount").GetDecimal())];

    [Fact]
    public async Task Phép_có_lương_và_ngày_lễ_được_trả_lương()
    {
        var w = await WorkerAsync();
        var admin = await api.LoginAsync();
        await api.WithDbAsync(async db =>
        {
            db.Add(new PublicHolidayEntity { Code = People.Code("L"), Name = "Lễ công ty", CompanyId = w.CompanyId, HolidayDate = Nov(20), IsActive = true });
            return await db.SaveChangesAsync();
        });
        await LeaveAsync(admin, w, w.AnnualId, Nov(2), Nov(3));
        await LeaveAsync(admin, w, w.UnpaidId, Nov(4), Nov(4));
        // Nửa ngày: sáng phép có lương, chiều đi làm
        await LeaveAsync(admin, w, w.AnnualId, Nov(5), Nov(5), "AM");
        await PunchAsync(w, Nov(5), "13:00", "17:00");
        // Nghỉ hai giờ cuối ca, vẫn đủ một công
        await LeaveAsync(admin, w, w.AnnualId, Nov(6), Nov(6), "HOURS", "15:00:00", "17:00:00");
        await PunchAsync(w, Nov(6), "08:00", "15:00");

        var (summary, payroll) = await RunMonthAsync(admin, w);
        Assert.Equal(2.75m, summary.PaidLeaveDays);
        Assert.Equal(1, summary.UnpaidLeaveDays);
        Assert.Equal(1, summary.HolidayDays);
        // 2 ngày phép + ngày 5 + ngày 6 + ngày lễ
        Assert.Equal(5, summary.PaidDays);
        Assert.Equal(21 - 6, summary.AbsentDays);
        Assert.Equal(4_000_000m, Lines(payroll, "BASIC").Single());
    }

    [Fact]
    public async Task Tăng_ca_trả_theo_loại_ngày_và_cộng_phần_ban_đêm()
    {
        var w = await WorkerAsync();
        var admin = await api.LoginAsync();
        async Task OvertimeAsync(DateOnly date, string from, string to, string type)
        {
            var id = (await admin.PostJsonAsync("/api/v1/overtime-request/create",
                new { employeeId = w.Id, workDate = date, fromTime = from, toTime = to, otType = type, reason = "Gấp", submit = true })).GetGuid();
            await admin.PostJsonAsync("/api/v1/overtime-request/approve", new { id });
        }

        await PunchAsync(w, Nov(2), "08:00", "23:00");
        await OvertimeAsync(Nov(2), "20:00:00", "23:00:00", "AFTER_SHIFT");
        await PunchAsync(w, Nov(7), "08:00", "12:00");
        await OvertimeAsync(Nov(7), "08:00:00", "12:00:00", "DAY_OFF");

        var (summary, payroll) = await RunMonthAsync(admin, w);
        // Ngày nghỉ hằng tuần chỉ trả theo tăng ca, không cộng thêm một công
        Assert.Equal(1, summary.PaidDays);
        // Lương giờ 100.000đ: 3 giờ × 150%, 4 giờ × 200%; một giờ đêm +30%, và +20% của 150%
        Assert.Equal([450_000m, 800_000m], Lines(payroll, "OVERTIME"));
        Assert.Equal([30_000m, 30_000m], Lines(payroll, "NIGHT"));
    }

    [Fact]
    public async Task Ca_đêm_được_cộng_ba_mươi_phần_trăm()
    {
        var w = await WorkerAsync(start: new TimeSpan(22, 0, 0), end: new TimeSpan(6, 0, 0));
        var admin = await api.LoginAsync();
        await PunchAsync(w, Nov(2), "21:30", "06:10");
        var recordId = await api.WithDbAsync(db => db.TimekeepingEntities.Where(x => x.EmployeeId == w.Id).Select(x => x.Id).SingleAsync());
        await admin.PostJsonAsync("/api/v1/timekeeping/adjust", new { id = recordId, note = "Tính lại" });
        var (summary, payroll) = await RunMonthAsync(admin, w);
        Assert.Equal(480, summary.TotalNightMinutes);
        Assert.Equal([240_000m], Lines(payroll, "NIGHT"));
    }

    [Fact]
    public async Task Nghỉ_theo_giờ_trừ_quỹ_đúng_số_giờ()
    {
        var w = await WorkerAsync();
        var client = await api.LoginAsync(w.Username, ApiFactory.UserPassword);
        DateOnly day = NextMonday();
        object Request(string from, string to) => new { dayOffConfigId = w.AnnualId, fromDate = day, toDate = day, session = "HOURS", fromTime = from, toTime = to, reason = "Khám răng" };

        // 11:00 đến 14:00 có một giờ nghỉ trưa nên chỉ tính hai giờ
        var preview = await client.PostJsonAsync("/api/v1/mobile/leave/preview-days", Request("11:00:00", "14:00:00"));
        Assert.Equal(2, preview.GetProperty("totalHours").GetDecimal());
        Assert.Equal(0.25m, preview.GetProperty("totalDays").GetDecimal());

        await client.PostJsonAsync("/api/v1/mobile/leave/create", Request("11:00:00", "14:00:00"));
        var overlapping = await client.PostAsJsonAsync("/api/v1/mobile/leave/create", Request("13:30:00", "15:00:00"));
        Assert.Equal(HttpStatusCode.BadRequest, overlapping.StatusCode);
        var outside = await client.PostAsJsonAsync("/api/v1/mobile/leave/create", Request("16:00:00", "18:00:00"));
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        await client.PostJsonAsync("/api/v1/mobile/leave/create", Request("14:00:00", "16:00:00"));

        var balance = await client.PostJsonAsync("/api/v1/mobile/leave/balance", new { year = day.Year });
        Assert.Equal(11.5m, balance.GetProperty("annualRemaining").GetDecimal());
    }

    [Fact]
    public async Task Đầu_năm_cấp_phép_theo_thâm_niên_và_chuyển_phép_dư()
    {
        var w = await WorkerAsync(new DateTime(2016, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        var newcomer = await api.EmployeeAsync(w.CompanyId, configure: x => x.JoinDate = new DateTime(2027, 9, 10, 0, 0, 0, DateTimeKind.Utc));
        var admin = await api.LoginAsync();
        await api.WithDbAsync(async db =>
        {
            var config = await db.DayOffConfigEntities.SingleAsync(x => x.Id == w.AnnualId);
            (config.AutoAllocate, config.SeniorityStepYears, config.CarryOverMaxDays, config.CarryOverExpiryMonth) = (true, 5, 5, 3);
            db.Add(new DayOffConfigEmployeeEntity { EmployeeId = w.Id, DayOffConfigId = w.AnnualId, Year = 2026, AllocatedDays = 12, AllocatedAt = DateTime.UtcNow });
            return await db.SaveChangesAsync();
        });
        await LeaveAsync(admin, w, w.AnnualId, Nov(2), Nov(5));

        var body = new { year = 2027, companyId = w.CompanyId };
        var first = await admin.PostJsonAsync("/api/v1/day-off-allocation/allocate-year", body);
        Assert.Equal(2, first.GetProperty("createdCount").GetInt32());
        var again = await admin.PostJsonAsync("/api/v1/day-off-allocation/allocate-year", body);
        Assert.Equal(0, again.GetProperty("createdCount").GetInt32());

        var rows = await api.WithDbAsync(db => db.DayOffConfigEmployeeEntities.Where(x => x.DayOffConfigId == w.AnnualId && x.Year == 2027).ToListAsync());
        var senior = rows.Single(x => x.EmployeeId == w.Id);
        // 11 năm tới cuối 2027: thêm 2 ngày; còn 8 ngày nhưng chỉ được chuyển 5, dùng tới hết tháng 3
        Assert.Equal((14m, 2m, 5m, new DateOnly(2027, 3, 31)), (senior.AllocatedDays, senior.SeniorityDays, senior.CarriedDays, senior.CarryExpiresOn!.Value));
        // Vào làm 10/9: bốn tháng
        Assert.Equal(4, rows.Single(x => x.EmployeeId == newcomer.Id).AllocatedDays);

        LeaveBalance balance = LeaveBalanceHelper.Create(senior, null, [(new DateOnly(2027, 2, 1), 3)]);
        Assert.Equal(16, balance.RemainingOn(new DateOnly(2027, 3, 1)));
        Assert.Equal(14, balance.RemainingOn(new DateOnly(2027, 4, 1)));
    }

    private static DateOnly NextMonday()
    {
        DateOnly day = BusinessDateHelper.Today().AddDays(3);
        while (day.DayOfWeek != DayOfWeek.Monday)
        {
            day = day.AddDays(1);
        }

        return day;
    }
}
