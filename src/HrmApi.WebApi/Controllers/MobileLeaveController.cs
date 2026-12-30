using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HrmApi.Application.Common.Constants;
using HrmApi.Application.DTOs.RegisterDayOff;
using HrmApi.Application.Features.DayOffAllocations;
using HrmApi.Application.Features.Mobile;
using HrmApi.Application.Features.RegisterDayOffs.Commands;
using HrmApi.Application.Features.RegisterDayOffs.Queries;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    [ApiController]
    [Authorize]
    [RequirePermission(PermissionCodes.MobileAccess)]
    [Route("api/v1/mobile/leave")]
    public class MobileLeaveController : ControllerBase
    {
        private readonly IMediator _mediator;
        public MobileLeaveController(IMediator mediator) => _mediator = mediator;

        [HttpPost("create")]
        public async Task<ActionResult<Guid>> Create([FromBody] CreateRegisterDayOffCommand command)
        {
            command.EmployeeId = null;
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("my-list")]
        public async Task<ActionResult<List<RegisterDayOffDto>>> MyList([FromBody] GetMyRegisterDayOffsQuery? query)
        {
            return Ok(await _mediator.Send(query ?? new GetMyRegisterDayOffsQuery()));
        }

        [HttpPost("cancel")]
        public async Task<ActionResult<bool>> Cancel([FromBody] CancelRegisterDayOffCommand command)
        {
            command.AsAdmin = false;
            var result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy đơn nghỉ phép.");
            return Ok(result);
        }

        [HttpPost("balance")]
        public async Task<ActionResult<MobileLeaveBalanceDto>> Balance([FromBody] GetMyLeaveBalanceQuery? query)
        {
            return Ok(await _mediator.Send(query ?? new GetMyLeaveBalanceQuery()));
        }

        [HttpPost("preview-days")]
        public async Task<ActionResult<PreviewLeaveDaysDto>> PreviewDays([FromBody] PreviewLeaveDaysQuery query)
        {
            return Ok(await _mediator.Send(query));
        }

        [HttpPost("pending-approvals")]
        public async Task<ActionResult<List<RegisterDayOffDto>>> PendingApprovals([FromBody] GetPendingApprovalsQuery? query)
        {
            return Ok(await _mediator.Send(query ?? new GetPendingApprovalsQuery()));
        }

        [HttpPost("approve")]
        public async Task<ActionResult<bool>> Approve([FromBody] ApproveRegisterDayOffCommand command)
        {
            command.AsAdmin = false;
            var result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy đơn nghỉ phép.");
            return Ok(result);
        }

        [HttpPost("reject")]
        public async Task<ActionResult<bool>> Reject([FromBody] RejectRegisterDayOffCommand command)
        {
            command.AsAdmin = false;
            var result = await _mediator.Send(command);
            if (!result) return NotFound("Không tìm thấy đơn nghỉ phép.");
            return Ok(result);
        }

        [HttpPost("team-calendar")]
        public async Task<ActionResult<List<LeaveCalendarEventDto>>> TeamCalendar([FromBody] GetMobileTeamCalendarQuery query)
        {
            return Ok(await _mediator.Send(query));
        }
    }
}
