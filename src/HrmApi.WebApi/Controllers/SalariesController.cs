using System.Threading;
using System.Threading.Tasks;
using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Salary;
using HrmApi.Application.Features.Integrations;
using HrmApi.Application.Features.PayrollAdjustments;
using HrmApi.Application.Features.Salaries;
using HrmApi.Application.Features.Salaries.Commands;
using HrmApi.Application.Features.Salaries.Queries;
using HrmApi.Application.Mappings;
using HrmApi.Domain.Enums;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HrmApi.Application.Common.Interfaces;

namespace HrmApi.WebApi.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/v1/salary")]
    public class SalariesController : ControllerBase
    {
        private readonly IMediator _mediator;
        public SalariesController(IMediator mediator) => _mediator = mediator;

        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.PayrollSalaryView)]
        public async Task<ActionResult<PagedResult<SalaryDto>>> GetPaged([FromBody] GetSalariesPagedQuery query)
            => Ok(await _mediator.Send(query));

        [HttpPost("detail")]
        [RequirePermission(PermissionCodes.PayrollSalaryView)]
        public async Task<ActionResult<SalaryDto>> GetDetail([FromBody] GetSalaryByIdQuery query)
        {
            var result = await _mediator.Send(query);
            if (result == null) return NotFound("Không tìm thấy phiếu lương.");
            return Ok(result);
        }

        [HttpPost("create")]
        [RequirePermission(PermissionCodes.PayrollSalaryCreate)]
        public async Task<ActionResult<Guid>> Create([FromBody] CreateSalaryCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("update")]
        [RequirePermission(PermissionCodes.PayrollSalaryUpdate)]
        public async Task<ActionResult<bool>> Update([FromBody] UpdateSalaryCommand command)
        {
            var result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy phiếu lương.");
            return Ok(result);
        }

        [HttpPost("approve")]
        [RequirePermission(PermissionCodes.PayrollSalaryApprove)]
        public async Task<ActionResult<bool>> Approve([FromBody] ApproveSalaryCommand command)
        {
            var result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy phiếu lương.");
            return Ok(result);
        }

        [HttpPost("mark-paid")]
        [RequirePermission(PermissionCodes.PayrollSalaryMarkPaid)]
        public async Task<ActionResult<bool>> MarkPaid([FromBody] MarkSalaryPaidCommand command)
        {
            var result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy phiếu lương.");
            return Ok(result);
        }

        [HttpPost("cancel")]
        [RequirePermission(PermissionCodes.PayrollSalaryCancel)]
        public async Task<ActionResult<bool>> Cancel([FromBody] CancelSalaryCommand command)
        {
            var result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy phiếu lương.");
            return Ok(result);
        }

        [HttpPost("preview-run")]
        [RequirePermission(PermissionCodes.PayrollSalaryCreate)]
        public async Task<ActionResult<PayrollPreviewResultDto>> PreviewRun([FromBody] PreviewPayrollRunQuery query)
        {
            return Ok(await _mediator.Send(query));
        }

        [HttpPost("run")]
        [RequirePermission(PermissionCodes.PayrollSalaryCreate)]
        public async Task<ActionResult<PayrollRunResultDto>> Run([FromBody] RunPayrollCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        /// <summary>So kỳ này với kỳ trước và liệt kê điểm bất thường trước khi chốt.</summary>
        [HttpPost("review-period")]
        [RequirePermission(PermissionCodes.PayrollSalaryApprove)]
        public async Task<ActionResult<PayrollReviewDto>> ReviewPeriod([FromBody] ReviewPayrollPeriodQuery query)
        {
            return Ok(await _mediator.Send(query));
        }

        [HttpPost("finalize-period")]
        [RequirePermission(PermissionCodes.PayrollSalaryApprove)]
        public async Task<ActionResult<int>> FinalizePeriod([FromBody] FinalizePayrollPeriodCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpGet("payslip-html")]
        [RequirePermission(PermissionCodes.PayrollSalaryView)]
        public async Task<IActionResult> PayslipHtml([FromQuery] Guid id, CancellationToken cancellationToken)
        {
            SalaryDto? salary = await _mediator.Send(new GetSalaryByIdQuery { Id = id }, cancellationToken);
            return salary == null
                ? NotFound("Không tìm thấy phiếu lương.")
                : Content(Application.Features.Salaries.PayslipHtml.Render(salary), "text/html; charset=utf-8");
        }

        [HttpPost("payslip-pdf")]
        [RequirePermission(PermissionCodes.PayrollSalaryView)]
        public async Task<IActionResult> PayslipPdf([FromBody] GetPayslipPdfQuery query, CancellationToken cancellationToken)
        {
            PayslipFile? file = await _mediator.Send(query, cancellationToken);
            return file == null ? NotFound("Không tìm thấy phiếu lương.") : File(file.Content, "application/pdf", file.FileName);
        }

        [HttpPost("send-payslips")]
        [RequirePermission(PermissionCodes.PayrollSalaryApprove)]
        public async Task<ActionResult<SendPayslipEmailsResultDto>> SendPayslips([FromBody] SendPayslipEmailsCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("export-bank-file")]
        [RequirePermission(PermissionCodes.PayrollSalaryView)]
        public async Task<IActionResult> ExportBankFile([FromBody] ExportBankPayrollFileCommand command)
        {
            SalaryExportFileResult file = await _mediator.Send(command);
            return File(file.Content, file.ContentType, file.FileName);
        }

        [HttpPost("export-bhxh")]
        [RequirePermission(PermissionCodes.PayrollSalaryView)]
        public async Task<IActionResult> ExportBhxh([FromBody] ExportBhxhFileCommand command)
        {
            SalaryExportFileResult file = await _mediator.Send(command);
            return File(file.Content, file.ContentType, file.FileName);
        }

        [HttpPost("export-accounting")]
        [RequirePermission(PermissionCodes.PayrollSalaryView)]
        public async Task<IActionResult> ExportAccounting([FromBody] ExportAccountingFileCommand command)
        {
            SalaryExportFileResult file = await _mediator.Send(command);
            return File(file.Content, file.ContentType, file.FileName);
        }
    }

    [ApiController]
    [Authorize]
    [Route("api/v1/allowance")]
    public class AllowancesController : ControllerBase
    {
        private readonly IMediator _mediator;
        public AllowancesController(IMediator mediator) => _mediator = mediator;

        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.PayrollAllowanceView)]
        public async Task<ActionResult<PagedResult<AllowanceDto>>> Pagination([FromBody] GetAllowancesPagedQuery query)
            => Ok(await _mediator.Send(query));

        [HttpPost("upsert")]
        [RequirePermission(PermissionCodes.PayrollAllowanceManage)]
        public async Task<ActionResult<Guid>> Upsert([FromBody] UpsertAllowanceCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("set-active")]
        [RequirePermission(PermissionCodes.PayrollAllowanceManage)]
        public async Task<ActionResult<bool>> SetActive([FromBody] SetAllowanceActiveCommand command)
        {
            return Ok(await _mediator.Send(command));
        }
    }

    [ApiController]
    [Authorize]
    [Route("api/v1/advance")]
    public class AdvancesController : ControllerBase
    {
        private readonly IMediator _mediator;
        public AdvancesController(IMediator mediator) => _mediator = mediator;

        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.PayrollAdvanceView)]
        public async Task<ActionResult<PagedResult<AdvanceDto>>> Pagination([FromBody] GetAdvancesPagedQuery query)
            => Ok(await _mediator.Send(query));

        [HttpPost("create")]
        [RequirePermission(PermissionCodes.PayrollAdvanceCreate)]
        public async Task<ActionResult<Guid>> Create([FromBody] CreateAdvanceCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("approve")]
        [RequirePermission(PermissionCodes.PayrollAdvanceApprove)]
        public async Task<ActionResult<bool>> Approve([FromBody] ReviewAdvanceCommand command)
        {
            command.Approve = true; return Ok(await _mediator.Send(command));
        }

        [HttpPost("reject")]
        [RequirePermission(PermissionCodes.PayrollAdvanceApprove)]
        public async Task<ActionResult<bool>> Reject([FromBody] ReviewAdvanceCommand command)
        {
            command.Approve = false; return Ok(await _mediator.Send(command));
        }

        [HttpPost("cancel")]
        [RequirePermission(PermissionCodes.PayrollAdvanceManage)]
        public async Task<ActionResult<bool>> Cancel([FromBody] CancelAdvanceCommand command)
        {
            return Ok(await _mediator.Send(command));
        }
    }

    [ApiController]
    [Authorize]
    [Route("api/v1/payroll-slip")]
    public class PayrollSlipsController : ControllerBase
    {
        private readonly IMediator _mediator;
        public PayrollSlipsController(IMediator mediator) => _mediator = mediator;

        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.PayrollAdjustmentView)]
        public async Task<ActionResult<PagedResult<PayrollSlipDto>>> Pagination([FromBody] GetPayrollSlipsPagedQuery query)
            => Ok(await _mediator.Send(query));

        [HttpPost("create")]
        [RequirePermission(PermissionCodes.PayrollAdjustmentManage)]
        public async Task<ActionResult<Guid>> Create([FromBody] CreatePayrollSlipCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("approve")]
        [RequirePermission(PermissionCodes.PayrollAdjustmentManage)]
        public async Task<ActionResult<bool>> Approve([FromBody] ReviewPayrollSlipCommand command)
        {
            command.Approve = true; return Ok(await _mediator.Send(command));
        }

        [HttpPost("reject")]
        [RequirePermission(PermissionCodes.PayrollAdjustmentManage)]
        public async Task<ActionResult<bool>> Reject([FromBody] ReviewPayrollSlipCommand command)
        {
            command.Approve = false; return Ok(await _mediator.Send(command));
        }
    }
}
