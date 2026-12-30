using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Models;
using HrmApi.Application.Features.Salaries;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/v1/salary-inquiry")]
    public class SalaryInquiriesController(IMediator mediator) : ControllerBase
    {
        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.PayrollInquiryView)]
        public async Task<ActionResult<PagedResult<SalaryInquiryDto>>> Pagination([FromBody] GetSalaryInquiriesPagedQuery query)
            => Ok(await mediator.Send(query));

        [HttpPost("detail")]
        [RequirePermission(PermissionCodes.PayrollInquiryView)]
        public async Task<ActionResult<SalaryInquiryDto>> Detail([FromBody] GetSalaryInquiryQuery query)
            => Ok(await mediator.Send(query));

        [HttpPost("reply")]
        [RequirePermission(PermissionCodes.PayrollInquiryReply)]
        public async Task<ActionResult<SalaryInquiryDto>> Reply([FromBody] ReplySalaryInquiryCommand command)
            => Ok(await mediator.Send(command));

        [HttpPost("resolve")]
        [RequirePermission(PermissionCodes.PayrollInquiryReply)]
        public async Task<ActionResult<SalaryInquiryDto>> Resolve([FromBody] ResolveSalaryInquiryCommand command)
            => Ok(await mediator.Send(command));
    }

    [ApiController]
    [Authorize]
    [RequirePermission(PermissionCodes.MobileAccess)]
    [Route("api/v1/mobile/salary-inquiry")]
    public class MobileSalaryInquiriesController(IMediator mediator) : ControllerBase
    {
        [HttpPost("my-list")]
        public async Task<ActionResult<List<SalaryInquiryDto>>> MyList([FromBody] GetMySalaryInquiriesQuery query)
            => Ok(await mediator.Send(query));

        [HttpPost("create")]
        public async Task<ActionResult<SalaryInquiryDto>> Create([FromBody] CreateSalaryInquiryCommand command)
            => Ok(await mediator.Send(command));

        [HttpPost("detail")]
        public async Task<ActionResult<SalaryInquiryDto>> Detail([FromBody] GetSalaryInquiryQuery query)
        {
            query.AsEmployee = true;
            return Ok(await mediator.Send(query));
        }

        [HttpPost("reply")]
        public async Task<ActionResult<SalaryInquiryDto>> Reply([FromBody] ReplySalaryInquiryCommand command)
        {
            command.AsEmployee = true;
            return Ok(await mediator.Send(command));
        }

        [HttpPost("resolve")]
        public async Task<ActionResult<SalaryInquiryDto>> Resolve([FromBody] ResolveSalaryInquiryCommand command)
        {
            command.AsEmployee = true;
            return Ok(await mediator.Send(command));
        }
    }

    /// <summary>Tải phiếu lương bằng địa chỉ ngắn hạn do ứng dụng xin trước đó. Địa chỉ tự nó là giấy phép nên không cần đăng nhập.</summary>
    [ApiController]
    [AllowAnonymous]
    [Route("api/v1/payslip-file")]
    public class PayslipFileController(IMediator mediator) : ControllerBase
    {
        [HttpGet("{token}")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Get(string token, CancellationToken cancellationToken)
        {
            PayslipFile? file = await mediator.Send(new GetPayslipByLinkQuery { Token = token }, cancellationToken);
            return file == null
                ? NotFound("Địa chỉ tải phiếu lương đã hết hạn. Vui lòng mở lại từ ứng dụng.")
                : File(file.Content, "application/pdf", file.FileName);
        }
    }
}
