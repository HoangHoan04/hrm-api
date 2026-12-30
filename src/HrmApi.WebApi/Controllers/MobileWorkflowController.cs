using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Exceptions;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Workflow;
using HrmApi.Application.Features.Core;
using HrmApi.Application.Features.Workflow;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    public sealed class MobileDecideRequest
    {
        public string Id { get; set; } = string.Empty;
        public bool Approve { get; set; }
        public string? Note { get; set; }
    }

    [ApiController]
    [Authorize]
    [RequirePermission(PermissionCodes.MobileAccess)]
    [Route("api/v1/mobile/workflow")]
    public class MobileWorkflowController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly CoreApprovalService _approvals;

        public MobileWorkflowController(IMediator mediator, CoreApprovalService approvals)
        {
            _mediator = mediator;
            _approvals = approvals;
        }

        /// <summary>Mọi đơn đang chờ người gọi duyệt, theo quy trình hoặc theo quyền.</summary>
        [HttpPost("approvals")]
        public async Task<CoreApprovalList> Approvals([FromBody] PagedRequest request, CancellationToken ct)
            => await _approvals.GetAsync(null, request.PageIndex, request.PageSize, ct);

        [HttpPost("decide")]
        public async Task<bool> Decide([FromBody] MobileDecideRequest request, CancellationToken ct)
        {
            try
            {
                await _approvals.DecideAsync(request.Id, new CoreDecideRequest { Action = request.Approve ? "APPROVE" : "REJECT", Comment = request.Note }, ct);
                return true;
            }
            catch (AlreadyDecidedException ex)
            {
                throw new BusinessException(ex.Message);
            }
        }

        [HttpPost("inbox")]
        public async Task<ActionResult<List<WorkflowInboxItemDto>>> Inbox([FromBody] GetWorkflowInboxQuery? query)
        {
            var q = query ?? new GetWorkflowInboxQuery();
            q.EmployeeId = null; // force current employee
            return Ok(await _mediator.Send(q));
        }

        [HttpPost("advance")]
        public async Task<ActionResult<bool>> Advance([FromBody] AdvanceWorkflowTaskCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("reject")]
        public async Task<ActionResult<bool>> Reject([FromBody] RejectWorkflowTaskCommand command)
        {
            return Ok(await _mediator.Send(command));
        }
    }
}
