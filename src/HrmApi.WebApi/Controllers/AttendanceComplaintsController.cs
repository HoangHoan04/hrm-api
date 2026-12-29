using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.AttendanceComplaint;
using HrmApi.Application.Features.AttendanceComplaints;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/v1/attendance-complaint")]
    public class AttendanceComplaintsController : ControllerBase
    {
        private readonly IMediator _mediator;
        public AttendanceComplaintsController(IMediator mediator) => _mediator = mediator;

        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.OperateAttendanceComplaintView)]
        public async Task<ActionResult<PagedResult<AttendanceComplaintDto>>> Pagination(
            [FromBody] GetAttendanceComplaintsPagedQuery query)
        {
            return Ok(await _mediator.Send(query));
        }

        [HttpPost("detail")]
        [RequirePermission(PermissionCodes.OperateAttendanceComplaintView)]
        public async Task<ActionResult<AttendanceComplaintDto>> Detail(
            [FromBody] GetAttendanceComplaintByIdQuery query)
        {
            var result = await _mediator.Send(query);
            return result == null ? NotFound() : Ok(result);
        }

        [HttpPost("create")]
        [RequirePermission(PermissionCodes.OperateAttendanceComplaintCreate)]
        public async Task<ActionResult<Guid>> Create([FromBody] CreateAttendanceComplaintCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("approve")]
        [RequirePermission(PermissionCodes.OperateAttendanceComplaintReview)]
        public async Task<ActionResult<bool>> Approve([FromBody] ReviewAttendanceComplaintCommand command)
        {
            command.Approve = true;
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("reject")]
        [RequirePermission(PermissionCodes.OperateAttendanceComplaintReview)]
        public async Task<ActionResult<bool>> Reject([FromBody] ReviewAttendanceComplaintCommand command)
        {
            command.Approve = false;
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("cancel")]
        [RequirePermission(PermissionCodes.OperateAttendanceComplaintManage)]
        public async Task<ActionResult<bool>> Cancel([FromBody] CancelAttendanceComplaintCommand command)
        {
            return Ok(await _mediator.Send(command));
        }
    }

    [ApiController]
    [Authorize]
    [RequirePermission(PermissionCodes.MobileAccess)]
    [Route("api/v1/mobile/attendance-complaint")]
    public class MobileAttendanceComplaintController : ControllerBase
    {
        private readonly IMediator _mediator;
        public MobileAttendanceComplaintController(IMediator mediator) => _mediator = mediator;

        [HttpPost("create")]
        public async Task<ActionResult<Guid>> Create([FromBody] CreateAttendanceComplaintCommand command)
        {
            command.EmployeeId = null;
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("my-list")]
        public async Task<ActionResult<List<AttendanceComplaintDto>>> MyList(
            [FromBody] GetMyAttendanceComplaintsQuery? query)
        {
            return Ok(await _mediator.Send(query ?? new GetMyAttendanceComplaintsQuery()));
        }

        [HttpPost("cancel")]
        public async Task<ActionResult<bool>> Cancel([FromBody] CancelAttendanceComplaintCommand command)
        {
            return Ok(await _mediator.Send(command));
        }
    }
}
