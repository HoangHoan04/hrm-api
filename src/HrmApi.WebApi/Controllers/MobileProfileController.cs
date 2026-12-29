using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Contract;
using HrmApi.Application.DTOs.Employee;
using HrmApi.Application.DTOs.Mobile;
using HrmApi.Application.DTOs.Organization;
using HrmApi.Application.Features.Mobile;
using HrmApi.WebApi.Authorization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    [ApiController]
    [Authorize]
    [RequirePermission(PermissionCodes.MobileAccess)]
    [Route("api/v1/mobile/profile")]
    public class MobileProfileController : ControllerBase
    {
        private readonly IMediator _mediator;
        public MobileProfileController(IMediator mediator) => _mediator = mediator;

        [HttpPost("contracts")]
        public async Task<ActionResult<List<ContractDto>>> Contracts([FromBody] GetMyContractsQuery? query)
        {
            return Ok(await _mediator.Send(query ?? new GetMyContractsQuery()));
        }

        [HttpPost("files")]
        public async Task<ActionResult<List<EmployeeFileDto>>> Files([FromBody] GetMyEmployeeFilesQuery? query)
        {
            return Ok(await _mediator.Send(query ?? new GetMyEmployeeFilesQuery()));
        }

        [HttpPost("directory")]
        public async Task<ActionResult<PagedResult<MobileDirectoryEmployeeDto>>> Directory([FromBody] GetMobileDirectoryQuery query)
        {
            return Ok(await _mediator.Send(query));
        }

        [HttpPost("org-chart")]
        public async Task<ActionResult<OrgChartNodeDto?>> OrgChart([FromBody] GetMyOrgChartQuery? query)
        {
            return Ok(await _mediator.Send(query ?? new GetMyOrgChartQuery()));
        }
    }
}
