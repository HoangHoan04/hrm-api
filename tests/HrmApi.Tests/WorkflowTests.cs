using System.Net;
using System.Net.Http.Json;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Entities.Organization;
using HrmApi.Domain.Entities.Workflow;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Tests;

[Collection(ApiCollection.Name)]
public sealed class WorkflowTests(ApiFactory api)
{
    private sealed record Setup(Guid LeaveId, HttpClient Employee, HttpClient Manager, HttpClient Hr, HttpClient Stranger);

    /// <summary>Đơn nghỉ qua hai bước: quản lý phòng rồi tới nhân sự.</summary>
    private async Task<Setup> TwoStepLeaveAsync()
    {
        var companyId = await api.CompanyAsync();
        var manager = await api.EmployeeAsync(companyId, "MANAGER");
        var hr = await api.EmployeeAsync(companyId, "HR");
        var stranger = await api.EmployeeAsync(companyId);
        var configId = await api.WithDbAsync(async db =>
        {
            DepartmentEntity department = new() { Code = People.Code("PB"), Name = "Phòng", CompanyId = companyId, ManagerId = manager.Id };
            DayOffConfigEntity config = new() { Code = People.Code("P"), Name = "Phép năm", CompanyId = companyId, DefaultDaysPerYear = 12 };
            WorkflowDefinitionEntity definition = new() { Code = People.Code("WF"), Name = "Nghỉ phép", EntityType = WorkflowEntityType.Leave, CompanyId = companyId };
            db.AddRange(department, config, definition,
                new WorkflowStepEntity { DefinitionId = definition.Id, StepOrder = 1, Name = "Quản lý", ApproverResolver = WorkflowApproverResolver.Manager },
                new WorkflowStepEntity { DefinitionId = definition.Id, StepOrder = 2, Name = "Nhân sự", ApproverResolver = WorkflowApproverResolver.Hr, IsFinal = true });
            await db.SaveChangesAsync();
            return (Config: config.Id, Department: department.Id);
        });
        var employee = await api.EmployeeAsync(companyId, configure: x => x.DepartmentId = configId.Department);
        var client = await api.LoginAsync(employee.Username, ApiFactory.UserPassword);
        DateOnly day = NextWeekday();
        var leave = await client.PostJsonAsync("/api/v1/mobile/leave/create",
            new { dayOffConfigId = configId.Config, fromDate = day, toDate = day, reason = "Việc nhà" });
        return new Setup(leave.GetGuid(), client,
            await api.LoginAsync(manager.Username, ApiFactory.UserPassword),
            await api.LoginAsync(hr.Username, ApiFactory.UserPassword),
            await api.LoginAsync(stranger.Username, ApiFactory.UserPassword));
    }

    private static DateOnly NextWeekday()
    {
        DateOnly day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            day = day.AddDays(1);
        }
        return day;
    }

    private Task<DayOffStatus> StatusAsync(Guid id)
        => api.WithDbAsync(db => db.RegisterDayOffEntities.Where(x => x.Id == id).Select(x => x.Status).FirstAsync());

    private Task<Guid> PendingTaskAsync(Guid leaveId) => api.WithDbAsync(db => (
        from t in db.WorkflowTaskEntities
        join i in db.WorkflowInstanceEntities on t.InstanceId equals i.Id
        where i.EntityId == leaveId && t.Status == WorkflowTaskStatus.Pending
        select t.Id).SingleAsync());

    [Fact]
    public async Task Đơn_hai_bước_chỉ_được_duyệt_sau_bước_cuối()
    {
        var s = await TwoStepLeaveAsync();
        await s.Manager.PostJsonAsync("/api/v1/mobile/leave/approve", new { id = s.LeaveId });
        Assert.Equal(DayOffStatus.PENDING, await StatusAsync(s.LeaveId));

        // Quản lý đã xong phần mình, không duyệt thay bước của nhân sự
        var again = await s.Manager.PostAsJsonAsync("/api/v1/mobile/leave/approve", new { id = s.LeaveId });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);

        // Nhân sự duyệt trong hộp thư thì chính đơn nghỉ được duyệt
        var inbox = await s.Hr.PostJsonAsync("/api/v1/mobile/workflow/inbox", new { });
        var taskId = await PendingTaskAsync(s.LeaveId);
        Assert.Contains(inbox.EnumerateArray(), x => x.GetProperty("taskId").GetGuid() == taskId);
        await s.Hr.PostJsonAsync("/api/v1/mobile/workflow/advance", new { taskId });
        Assert.Equal(DayOffStatus.APPROVED, await StatusAsync(s.LeaveId));
    }

    [Fact]
    public async Task Người_ngoài_không_duyệt_được_qua_hộp_thư()
    {
        var s = await TwoStepLeaveAsync();
        var taskId = await PendingTaskAsync(s.LeaveId);
        var response = await s.Stranger.PostAsJsonAsync("/api/v1/mobile/workflow/advance", new { taskId });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(taskId, await PendingTaskAsync(s.LeaveId));
    }

    [Fact]
    public async Task Hủy_đơn_thì_việc_duyệt_cũng_dừng()
    {
        var s = await TwoStepLeaveAsync();
        await s.Employee.PostJsonAsync("/api/v1/mobile/leave/cancel", new { id = s.LeaveId });
        Assert.Equal(DayOffStatus.CANCELLED, await StatusAsync(s.LeaveId));
        Assert.Equal(WorkflowInstanceStatus.Cancelled, await api.WithDbAsync(db =>
            db.WorkflowInstanceEntities.Where(x => x.EntityId == s.LeaveId).Select(x => x.Status).SingleAsync()));
    }
}
