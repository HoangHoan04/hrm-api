using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Settings;
using HrmApi.Application.Features.Settings;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/v1/webhook-subscription")]
    public class WebhookSubscriptionsController : ControllerBase
    {
        private readonly IMediator _mediator;
        public WebhookSubscriptionsController(IMediator mediator) => _mediator = mediator;

        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.SystemSettingsView)]
        public async Task<ActionResult<PagedResult<WebhookSubscriptionDto>>> GetPaged([FromBody] GetWebhookSubscriptionsPagedQuery query)
            => Ok(await _mediator.Send(query));

        [HttpPost("detail")]
        [RequirePermission(PermissionCodes.SystemSettingsView)]
        public async Task<ActionResult<WebhookSubscriptionDto>> GetDetail([FromBody] GetWebhookSubscriptionByIdQuery query)
        {
            WebhookSubscriptionDto? result = await _mediator.Send(query);
            if (result == null) return NotFound("Không tìm thấy webhook.");
            return Ok(result);
        }

        [HttpPost("create")]
        [RequirePermission(PermissionCodes.SystemSettingsManage)]
        public async Task<ActionResult<Guid>> Create([FromBody] CreateWebhookSubscriptionCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("update")]
        [RequirePermission(PermissionCodes.SystemSettingsManage)]
        public async Task<ActionResult<bool>> Update([FromBody] UpdateWebhookSubscriptionCommand command)
        {
            bool result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy webhook.");
            return Ok(result);
        }

        [HttpPost("delete")]
        [RequirePermission(PermissionCodes.SystemSettingsManage)]
        public async Task<ActionResult<bool>> Delete([FromBody] DeleteWebhookSubscriptionCommand command)
        {
            bool result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy webhook.");
            return Ok(result);
        }

        [HttpPost("event-types")]
        [RequirePermission(PermissionCodes.SystemSettingsView)]
        public ActionResult<IReadOnlyList<string>> GetEventTypes() => Ok(WebhookEventTypes.All);

        [HttpPost("send-test")]
        [RequirePermission(PermissionCodes.SystemSettingsManage)]
        public async Task<ActionResult<bool>> SendTest([FromBody] SendWebhookTestCommand command)
            => await _mediator.Send(command) ? Ok(true) : NotFound("Không tìm thấy webhook.");
    }
}
