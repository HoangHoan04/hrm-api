using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HrmApi.Application.Common.Constants;
using HrmApi.Application.DTOs.Mobile;
using HrmApi.Application.DTOs.OvertimeRequest;
using HrmApi.Application.DTOs.Timekeeping;
using HrmApi.Application.Features.Mobile;
using HrmApi.Application.Features.MobileTimekeeping.Commands;
using HrmApi.Application.Features.MobileTimekeeping.Queries;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    [ApiController]
    [Authorize]
    [RequirePermission(PermissionCodes.MobileAccess)]
    [Route("api/v1/mobile/timekeeping")]
    public class MobileTimekeepingController : ControllerBase
    {
        private readonly IMediator _mediator;
        public MobileTimekeepingController(IMediator mediator) => _mediator = mediator;

        [HttpPost("today")]
        public async Task<ActionResult<MobileTodayDto>> Today([FromBody] GetMobileTodayQuery? query)
        {
            return Ok(await _mediator.Send(query ?? new GetMobileTodayQuery()));
        }

        [HttpPost("check-in")]
        public async Task<ActionResult<MobileTodayDto>> CheckIn([FromBody] MobileCheckInCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("check-out")]
        public async Task<ActionResult<MobileTodayDto>> CheckOut([FromBody] MobileCheckOutCommand command)
        {
            return Ok(await _mediator.Send(command));
        }

        [HttpPost("month")]
        public async Task<ActionResult<MobileMonthDto>> Month([FromBody] GetMobileMonthQuery query)
        {
            return Ok(await _mediator.Send(query));
        }

        [HttpPost("team-month")]
        public async Task<ActionResult<MobileTeamMonthDto>> TeamMonth([FromBody] GetMobileTeamMonthQuery query)
        {
            return Ok(await _mediator.Send(query));
        }

        [HttpPost("my-ot")]
        public async Task<ActionResult<List<OvertimeRequestDto>>> MyOt([FromBody] GetMyOvertimeRequestsQuery? query)
        {
            return Ok(await _mediator.Send(query ?? new GetMyOvertimeRequestsQuery()));
        }

        [HttpPost("create-ot")]
        public async Task<ActionResult<Guid>> CreateOt([FromBody] CreateMyOvertimeRequestCommand command)
        {
            return Ok(await _mediator.Send(command));
        }
    }
}
