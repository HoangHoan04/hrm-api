using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Features.External;
using HrmApi.Application.Features.Integrations;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers;

/// <summary>API cho hệ thống ngoài (CRM, WMS, máy chấm công), gọi bằng header X-Api-Key.</summary>
[ApiController]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationHandler.SchemeName)]
[Route("api/v1/external")]
public class ExternalController(ExternalQueries queries, IMediator mediator, ICurrentUserService currentUser) : ControllerBase
{
    private const int MaxPunchRows = 5000;

    [HttpGet("employees")]
    public async Task<IActionResult> GetEmployees([FromQuery] DateTime? updatedSince, [FromQuery] int page = 1, [FromQuery] int pageSize = 100, CancellationToken ct = default)
        => Ok(await queries.GetEmployeesAsync(updatedSince, page, pageSize, ct));

    [HttpGet("branches")]
    public async Task<IActionResult> GetBranches(CancellationToken ct) => Ok(await queries.GetBranchesAsync(ct));

    [HttpGet("departments")]
    public async Task<IActionResult> GetDepartments(CancellationToken ct) => Ok(await queries.GetDepartmentsAsync(ct));

    [HttpGet("timekeeping-summaries")]
    public async Task<IActionResult> GetTimekeepingSummaries([FromQuery] int year, [FromQuery] int month, [FromQuery] int page = 1, [FromQuery] int pageSize = 100, CancellationToken ct = default)
        => Ok(await queries.GetTimekeepingSummariesAsync(year, month, page, pageSize, ct));

    /// <summary>Nhận lượt chấm công từ máy. Gửi lại cùng dữ liệu không làm sai kết quả.</summary>
    [HttpPost("punches")]
    public async Task<ActionResult<ImportPunchCsvResultDto>> ImportPunches([FromBody] List<PunchCsvRowDto> rows, CancellationToken ct)
        => rows.Count > MaxPunchRows
            ? BadRequest($"Mỗi lần gửi tối đa {MaxPunchRows} lượt.")
            : Ok(await mediator.Send(new ImportPunchCsvCommand { Rows = rows, CompanyId = currentUser.CompanyId, MergePunches = true }, ct));
}
