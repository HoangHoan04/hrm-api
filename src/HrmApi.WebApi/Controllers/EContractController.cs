using HrmApi.Application.Common.Constants;
using HrmApi.Application.DTOs.Recruitment;
using HrmApi.Application.Features.EContracts;
using HrmApi.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmApi.WebApi.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/v1/e-contract")]
    public class EContractController(EContractService service) : ControllerBase
    {
        private const int MaxWebhookBytes = 30 * 1024 * 1024;

        [HttpPost("config")]
        [RequirePermission(PermissionCodes.HrContractManage)]
        public async Task<EContractConfigDto?> Config(CancellationToken ct) => await service.GetConfigAsync(ct);

        [HttpPost("save-config")]
        [RequirePermission(PermissionCodes.HrContractManage)]
        public async Task<bool> SaveConfig([FromBody] EContractConfigDto config, CancellationToken ct)
        {
            await service.SaveConfigAsync(config, ct);
            return true;
        }

        [HttpPost("template-fields")]
        [RequirePermission(PermissionCodes.HrContractTypeView)]
        public object TemplateFields() => new { fields = ContractDocument.Fields.Select(x => new { key = x.Key, label = x.Value }), defaultTemplate = ContractDocument.DefaultTemplate };

        [HttpPost("pdf")]
        [RequirePermission(PermissionCodes.HrContractView)]
        public async Task<IActionResult> Pdf([FromBody] IdRequest request, CancellationToken ct)
        {
            (string fileName, byte[] content) = await service.PdfAsync(request.Id, ct);
            return File(content, "application/pdf", fileName);
        }

        [HttpPost("send")]
        [RequirePermission(PermissionCodes.HrContractSign)]
        public async Task<bool> Send([FromBody] IdRequest request, CancellationToken ct)
        {
            await service.SendAsync(request.Id, ct);
            return true;
        }

        [HttpPost("refresh")]
        [RequirePermission(PermissionCodes.HrContractSign)]
        public async Task<bool> Refresh([FromBody] IdRequest request, CancellationToken ct)
        {
            await service.RefreshAsync(request.Id, ct);
            return true;
        }

        [HttpPost("record")]
        [RequirePermission(PermissionCodes.HrContractSign)]
        public async Task<bool> Record([FromBody] RecordESignRequest request, CancellationToken ct)
        {
            await service.RecordAsync(request, ct);
            return true;
        }

        /// <summary>Nhà cung cấp báo kết quả ký. Xác thực bằng chữ ký HMAC ở header X-Signature.</summary>
        [HttpPost("webhook")]
        [AllowAnonymous]
        [RequestSizeLimit(MaxWebhookBytes)]
        public async Task<bool> Webhook(CancellationToken ct)
        {
            using MemoryStream body = new();
            await Request.Body.CopyToAsync(body, ct);
            await service.ReceiveAsync(body.ToArray(), Request.Headers["X-Signature"], ct);
            return true;
        }
    }
}
