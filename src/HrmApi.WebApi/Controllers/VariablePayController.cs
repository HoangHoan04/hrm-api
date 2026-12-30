using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Recruitment;
using HrmApi.Application.Features.VariablePay;
using HrmApi.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/salary-formula")]
public class SalaryFormulaController(SalaryFormulaService service) : ControllerBase
{
    [HttpPost("list")]
    [RequirePermission(PermissionCodes.PayrollConfigView)]
    public async Task<List<SalaryFormulaDto>> List(CancellationToken ct) => await service.ListAsync(ct);

    [HttpPost("variables")]
    [RequirePermission(PermissionCodes.PayrollConfigView)]
    public async Task<SalaryFormulaVariablesDto> Variables(CancellationToken ct) => await service.VariablesAsync(ct);

    [HttpPost("save")]
    [RequirePermission(PermissionCodes.PayrollConfigUpdate)]
    public async Task<Guid> Save([FromBody] SalaryFormulaDto request, CancellationToken ct) => await service.SaveAsync(request, ct);

    /// <summary>Trả về phiếu lương thử của nhân viên nên cần cả quyền sửa cấu hình lương.</summary>
    [HttpPost("try")]
    [RequirePermission(PermissionCodes.PayrollConfigUpdate)]
    public async Task<TrySalaryFormulaResult> Try([FromBody] TrySalaryFormulaRequest request, CancellationToken ct) => await service.TryAsync(request, ct);

    [HttpPost("delete")]
    [RequirePermission(PermissionCodes.PayrollConfigUpdate)]
    public async Task<bool> Delete([FromBody] IdRequest request, CancellationToken ct)
    {
        await service.DeleteAsync(request.Id, ct);
        return true;
    }
}

[ApiController]
[Authorize]
[Route("api/v1/piecework")]
public class PieceWorkController(PieceWorkService service) : ControllerBase
{
    [HttpPost("rates")]
    [RequirePermission(PermissionCodes.PayrollPieceworkView)]
    public async Task<List<PieceRateDto>> Rates(CancellationToken ct) => await service.RatesAsync(ct);

    [HttpPost("save-rate")]
    [RequirePermission(PermissionCodes.PayrollPieceworkManage)]
    public async Task<Guid> SaveRate([FromBody] PieceRateDto request, CancellationToken ct) => await service.SaveRateAsync(request, ct);

    [HttpPost("pagination")]
    [RequirePermission(PermissionCodes.PayrollPieceworkView)]
    public async Task<PagedResult<PieceWorkDto>> Page([FromBody] VariablePayPageQuery request, CancellationToken ct) => await service.PageAsync(request, ct);

    [HttpPost("add")]
    [RequirePermission(PermissionCodes.PayrollPieceworkManage)]
    public async Task<int> Add([FromBody] List<PieceWorkRow> rows, CancellationToken ct) => await service.AddAsync(rows, ct);

    [HttpPost("delete")]
    [RequirePermission(PermissionCodes.PayrollPieceworkManage)]
    public async Task<bool> Delete([FromBody] IdRequest request, CancellationToken ct)
    {
        await service.DeleteAsync(request.Id, ct);
        return true;
    }

    [HttpPost("commissions")]
    [RequirePermission(PermissionCodes.PayrollPieceworkView)]
    public async Task<PagedResult<CommissionDto>> Commissions([FromBody] VariablePayPageQuery request, CancellationToken ct) => await service.CommissionsAsync(request, ct);

    /// <summary>Nhập tay; phần do CRM gửi giữ nguyên.</summary>
    [HttpPost("import-commissions")]
    [RequirePermission(PermissionCodes.PayrollPieceworkManage)]
    public async Task<ImportCommissionResult> ImportCommissions([FromBody] ImportCommissionRequest request, CancellationToken ct) => await service.ImportCommissionsAsync(request, null, ct);
}
