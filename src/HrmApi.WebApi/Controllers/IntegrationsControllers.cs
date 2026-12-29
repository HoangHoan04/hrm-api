using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Settings;
using HrmApi.Application.Features.Integrations;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/v1/sms-gateway-config")]
    public class SmsGatewayConfigsController : ControllerBase
    {
        private readonly IMediator _mediator;
        public SmsGatewayConfigsController(IMediator mediator) => _mediator = mediator;

        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.IntegrationsView)]
        public async Task<ActionResult<PagedResult<SmsGatewayConfigDto>>> GetPaged([FromBody] GetSmsGatewayConfigsPagedQuery query)
            => Ok(await _mediator.Send(query));

        [HttpPost("detail")]
        [RequirePermission(PermissionCodes.IntegrationsView)]
        public async Task<ActionResult<SmsGatewayConfigDto>> GetDetail([FromBody] GetSmsGatewayConfigByIdQuery query)
        {
            SmsGatewayConfigDto? result = await _mediator.Send(query);
            if (result == null) return NotFound("Không tìm thấy cấu hình SMS.");
            return Ok(result);
        }

        [HttpPost("create")]
        [RequirePermission(PermissionCodes.IntegrationsManage)]
        public async Task<ActionResult<Guid>> Create([FromBody] CreateSmsGatewayConfigCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("update")]
        [RequirePermission(PermissionCodes.IntegrationsManage)]
        public async Task<ActionResult<bool>> Update([FromBody] UpdateSmsGatewayConfigCommand command)
        {
            bool result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy cấu hình SMS.");
            return Ok(result);
        }

        [HttpPost("delete")]
        [RequirePermission(PermissionCodes.IntegrationsManage)]
        public async Task<ActionResult<bool>> Delete([FromBody] DeleteSmsGatewayConfigCommand command)
        {
            bool result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy cấu hình SMS.");
            return Ok(result);
        }

        [HttpPost("send-test")]
        [RequirePermission(PermissionCodes.IntegrationsManage)]
        public async Task<IActionResult> SendTest([FromBody] SendSmsTestCommand command)
        {
            return Ok(new { message = await _mediator.Send(command) });
        }
    }

    [ApiController]
    [Authorize]
    [Route("api/v1/zalo-oa-config")]
    public class ZaloOaConfigsController : ControllerBase
    {
        private readonly IMediator _mediator;
        public ZaloOaConfigsController(IMediator mediator) => _mediator = mediator;

        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.IntegrationsView)]
        public async Task<ActionResult<PagedResult<ZaloOaConfigDto>>> GetPaged([FromBody] GetZaloOaConfigsPagedQuery query)
            => Ok(await _mediator.Send(query));

        [HttpPost("detail")]
        [RequirePermission(PermissionCodes.IntegrationsView)]
        public async Task<ActionResult<ZaloOaConfigDto>> GetDetail([FromBody] GetZaloOaConfigByIdQuery query)
        {
            ZaloOaConfigDto? result = await _mediator.Send(query);
            if (result == null) return NotFound("Không tìm thấy cấu hình Zalo OA.");
            return Ok(result);
        }

        [HttpPost("create")]
        [RequirePermission(PermissionCodes.IntegrationsManage)]
        public async Task<ActionResult<Guid>> Create([FromBody] CreateZaloOaConfigCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("update")]
        [RequirePermission(PermissionCodes.IntegrationsManage)]
        public async Task<ActionResult<bool>> Update([FromBody] UpdateZaloOaConfigCommand command)
        {
            bool result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy cấu hình Zalo OA.");
            return Ok(result);
        }

        [HttpPost("delete")]
        [RequirePermission(PermissionCodes.IntegrationsManage)]
        public async Task<ActionResult<bool>> Delete([FromBody] DeleteZaloOaConfigCommand command)
        {
            bool result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy cấu hình Zalo OA.");
            return Ok(result);
        }
    }

    [ApiController]
    [Route("api/v1/integrations")]
    public class IntegrationsController : ControllerBase
    {
        private readonly IMediator _mediator;
        public IntegrationsController(IMediator mediator) => _mediator = mediator;

        [HttpGet("status")]
        [Authorize]
        [RequirePermission(PermissionCodes.IntegrationsView)]
        public async Task<ActionResult<IntegrationStatusResultDto>> GetStatus()
            => Ok(await _mediator.Send(new GetIntegrationStatusQuery()));

        [HttpPost("status")]
        [Authorize]
        [RequirePermission(PermissionCodes.IntegrationsView)]
        public async Task<ActionResult<IntegrationStatusResultDto>> RefreshStatus()
            => Ok(await _mediator.Send(new RefreshIntegrationStatusCommand()));

        [HttpPost("outbox/pagination")]
        [Authorize]
        [RequirePermission(PermissionCodes.IntegrationsView)]
        public async Task<ActionResult<PagedResult<OutboxMessageDto>>> GetOutbox([FromBody] GetOutboxMessagesPagedQuery query)
            => Ok(await _mediator.Send(query));

        [HttpPost("outbox/retry")]
        [Authorize]
        [RequirePermission(PermissionCodes.IntegrationsManage)]
        public async Task<ActionResult<bool>> RetryOutbox([FromBody] RetryOutboxMessageCommand command)
            => await _mediator.Send(command) ? Ok(true) : NotFound("Không tìm thấy tin.");

        [HttpPost("zalo/send-test")]
        [Authorize]
        [RequirePermission(PermissionCodes.IntegrationsManage)]
        public async Task<IActionResult> ZaloSendTest([FromBody] SendZaloTestCommand command)
        {
            return Ok(new { message = await _mediator.Send(command) });
        }
    }
}
