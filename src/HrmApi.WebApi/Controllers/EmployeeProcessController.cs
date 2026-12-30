using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Models;
using HrmApi.Application.DTOs.Recruitment;
using HrmApi.Application.Features.Processes;
using HrmApi.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    public sealed record StartProcessRequest(Guid EmployeeId, string? Kind, DateOnly? Date);
    public sealed record MyTasksRequest(bool IncludeDone);

    [ApiController]
    [Authorize]
    [Route("api/v1/employee-process")]
    public class EmployeeProcessController(EmployeeProcessService service) : ControllerBase
    {
        [HttpPost("templates")]
        [RequirePermission(PermissionCodes.HrProcessView)]
        public async Task<List<ProcessTemplateDto>> Templates(CancellationToken ct) => await service.TemplatesAsync(ct);

        [HttpPost("save-template")]
        [RequirePermission(PermissionCodes.HrProcessManage)]
        public async Task<Guid> SaveTemplate([FromBody] SaveProcessTemplateRequest request, CancellationToken ct) => await service.SaveTemplateAsync(request, ct);

        [HttpPost("delete-template")]
        [RequirePermission(PermissionCodes.HrProcessManage)]
        public async Task<bool> DeleteTemplate([FromBody] IdRequest request, CancellationToken ct)
        {
            await service.DeleteTemplateAsync(request.Id, ct);
            return true;
        }

        [HttpPost("pagination")]
        [RequirePermission(PermissionCodes.HrProcessView)]
        public async Task<PagedResult<ProcessDto>> Page([FromBody] ProcessPageQuery query, CancellationToken ct) => await service.PageAsync(query, ct);

        [HttpPost("detail")]
        [RequirePermission(PermissionCodes.HrProcessView)]
        public async Task<ProcessDto> Detail([FromBody] IdRequest request, CancellationToken ct) => await service.DetailAsync(request.Id, ct);

        [HttpPost("start")]
        [RequirePermission(PermissionCodes.HrProcessManage)]
        public async Task<Guid> Start([FromBody] StartProcessRequest request, CancellationToken ct) => await service.StartAsync(request.EmployeeId, request.Kind, request.Date, ct);

        [HttpPost("cancel")]
        [RequirePermission(PermissionCodes.HrProcessManage)]
        public async Task<bool> Cancel([FromBody] IdRequest request, CancellationToken ct)
        {
            await service.CancelAsync(request.Id, ct);
            return true;
        }

        [HttpPost("my-tasks")]
        public async Task<List<ProcessTaskDto>> MyTasks([FromBody] MyTasksRequest request, CancellationToken ct) => await service.MyTasksAsync(request.IncludeDone, ct);

        [HttpPost("complete-task")]
        public async Task<bool> CompleteTask([FromBody] CompleteTaskRequest request, CancellationToken ct)
        {
            await service.CompleteAsync(request, ct);
            return true;
        }
    }
}
