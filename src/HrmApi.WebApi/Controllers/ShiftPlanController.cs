using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Recruitment;
using HrmApi.Application.Features.Expenses;
using HrmApi.Application.Features.MobileTimekeeping;
using HrmApi.Application.Features.ShiftPlans;
using HrmApi.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/shift-plan")]
public class ShiftPlanController(ShiftPlanService service) : ControllerBase
{
    [HttpPost("demands")]
    [RequirePermission(PermissionCodes.OperateWorkScheduleView)]
    public async Task<List<ShiftDemandDto>> Demands(CancellationToken ct) => await service.DemandsAsync(ct);

    [HttpPost("save-demand")]
    [RequirePermission(PermissionCodes.OperateWorkScheduleCreate)]
    public async Task<bool> SaveDemand([FromBody] ShiftDemandDto request, CancellationToken ct)
    {
        await service.SaveDemandAsync(request, ct);
        return true;
    }

    [HttpPost("run")]
    [RequirePermission(PermissionCodes.OperateWorkScheduleCreate)]
    public async Task<ShiftPlanResult> Run([FromBody] ShiftPlanRequest request, CancellationToken ct) => await service.PlanAsync(request, ct);

    [HttpPost("registrations")]
    [RequirePermission(PermissionCodes.OperateWorkScheduleView)]
    public async Task<List<ShiftRegistrationDto>> Registrations([FromBody] DateRangeRequest request, CancellationToken ct) => await service.RegistrationsAsync(request, ct);

    [HttpPost("my-registrations")]
    public async Task<List<ShiftRegistrationDto>> MyRegistrations([FromBody] DateRangeRequest request, CancellationToken ct) => await service.MyRegistrationsAsync(request, ct);

    [HttpPost("my-schedule")]
    public async Task<List<MyShiftDto>> MySchedule([FromBody] DateRangeRequest request, CancellationToken ct) => await service.MyScheduleAsync(request, ct);

    [HttpPost("shifts")]
    public async Task<List<ShiftOptionDto>> Shifts(CancellationToken ct) => await service.ShiftsAsync(ct);

    [HttpPost("register")]
    public async Task<int> Register([FromBody] RegisterShiftRequest request, CancellationToken ct) => await service.RegisterAsync(request, ct);

    [HttpPost("cancel-registration")]
    public async Task<bool> CancelRegistration([FromBody] IdRequest request, CancellationToken ct)
    {
        await service.CancelRegistrationAsync(request.Id, ct);
        return true;
    }
}

[ApiController]
[Authorize]
[Route("api/v1/shift-swap")]
public class ShiftSwapController(ShiftSwapService service) : ControllerBase
{
    [HttpPost("pagination")]
    [RequirePermission(PermissionCodes.OperateShiftSwapView)]
    public async Task<PagedResult<ShiftSwapDto>> Page([FromBody] ShiftSwapPageQuery request, CancellationToken ct) => await service.PageAsync(request, ct);

    /// <summary>Quyền duyệt do bước quy trình hoặc quyền của người gọi quyết định, kiểm tra trong dịch vụ.</summary>
    [HttpPost("review")]
    public async Task<bool> Review([FromBody] ReviewShiftSwapCommand request, CancellationToken ct) => await service.ReviewAsync(request, ct);

    [HttpPost("mine")]
    public async Task<PagedResult<ShiftSwapDto>> Mine([FromBody] ShiftSwapPageQuery request, CancellationToken ct) => await service.MineAsync(request, ct);

    [HttpPost("peers")]
    public async Task<List<SwapPeerDto>> Peers([FromBody] SwapPeersRequest request, CancellationToken ct) => await service.PeersAsync(request.WorkDate, ct);

    [HttpPost("create")]
    public async Task<Guid> Create([FromBody] CreateShiftSwapRequest request, CancellationToken ct) => await service.CreateAsync(request, ct);

    [HttpPost("respond")]
    public async Task<bool> Respond([FromBody] RespondShiftSwapRequest request, CancellationToken ct)
    {
        await service.RespondAsync(request, ct);
        return true;
    }

    [HttpPost("cancel")]
    public async Task<bool> Cancel([FromBody] IdRequest request, CancellationToken ct)
    {
        await service.CancelAsync(request.Id, ct);
        return true;
    }
}

[ApiController]
[Authorize]
[Route("api/v1/punch-alert")]
public class PunchAlertController(PunchGuard service) : ControllerBase
{
    [HttpPost("pagination")]
    [RequirePermission(PermissionCodes.OperatePunchAlertView)]
    public async Task<PagedResult<PunchAlertDto>> Page([FromBody] PunchAlertPageQuery request, CancellationToken ct) => await service.PageAsync(request, ct);

    [HttpPost("logs")]
    [RequirePermission(PermissionCodes.OperatePunchAlertView)]
    public async Task<List<PunchLogDto>> Logs([FromBody] PunchLogRequest request, CancellationToken ct) => await service.LogsAsync(request, ct);

    [HttpPost("review")]
    [RequirePermission(PermissionCodes.OperatePunchAlertReview)]
    public async Task<bool> Review([FromBody] ReviewPunchAlertRequest request, CancellationToken ct)
    {
        await service.ReviewAsync(request, ct);
        return true;
    }
}

[ApiController]
[Authorize]
[Route("api/v1/expense")]
public class ExpenseController(ExpenseService service) : ControllerBase
{
    [HttpPost("pagination")]
    [RequirePermission(PermissionCodes.PayrollExpenseView)]
    public async Task<PagedResult<ExpenseClaimDto>> Page([FromBody] ExpensePageQuery request, CancellationToken ct) => await service.PageAsync(request, ct);

    [HttpPost("mine")]
    public async Task<PagedResult<ExpenseClaimDto>> Mine([FromBody] ExpensePageQuery request, CancellationToken ct) => await service.MineAsync(request, ct);

    [HttpPost("detail")]
    public async Task<ExpenseDetailDto> Detail([FromBody] IdRequest request, CancellationToken ct) => await service.DetailAsync(request.Id, ct);

    [HttpPost("save")]
    public async Task<Guid> Save([FromBody] SaveExpenseRequest request, CancellationToken ct) => await service.SaveAsync(request, ct);

    [HttpPost("cancel")]
    public async Task<bool> Cancel([FromBody] IdRequest request, CancellationToken ct)
    {
        await service.CancelAsync(request.Id, ct);
        return true;
    }

    /// <summary>Quyền duyệt do bước quy trình hoặc quyền của người gọi quyết định, kiểm tra trong dịch vụ.</summary>
    [HttpPost("review")]
    public async Task<bool> Review([FromBody] ReviewExpenseCommand request, CancellationToken ct) => await service.ReviewAsync(request, ct);

    [HttpPost("pay")]
    [RequirePermission(PermissionCodes.PayrollExpenseManage)]
    public async Task<bool> Pay([FromBody] IdRequest request, CancellationToken ct)
    {
        await service.PayAsync(request.Id, ct);
        return true;
    }

    [HttpPost("limits")]
    [RequirePermission(PermissionCodes.PayrollExpenseView)]
    public async Task<List<ExpenseLimitDto>> Limits(CancellationToken ct) => await service.LimitsAsync(ct);

    [HttpPost("save-limit")]
    [RequirePermission(PermissionCodes.PayrollExpenseManage)]
    public async Task<bool> SaveLimit([FromBody] ExpenseLimitDto request, CancellationToken ct)
    {
        await service.SaveLimitAsync(request, ct);
        return true;
    }
}
