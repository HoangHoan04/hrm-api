using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.Common.Services;
using HrmApi.Application.Features.Contracts.Commands;
using HrmApi.Domain.Entities.Contract;
using HrmApi.Domain.Entities.Settings;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmApi.Application.Features.EContracts;

public sealed class EContractConfigDto
{
    public string? Name { get; set; }
    public string? ApiUrl { get; set; }

    /// <summary>Khi đọc chỉ hiện vài ký tự cuối; khi lưu, để nguyên dạng che là giữ khóa cũ.</summary>
    public string? ApiKey { get; set; }
    public string? WebhookSecret { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class RecordESignRequest
{
    public Guid Id { get; set; }
    public string? NationalId { get; set; }
    public DateTime? SignDate { get; set; }
    public string? FileUrl { get; set; }
}

/// <summary>Hợp đồng lao động điện tử: xuất PDF, gửi nhà cung cấp eContract ký, nhận kết quả và mã định danh.</summary>
public sealed partial class EContractService(
    IApplicationDbContext db, ICurrentUserService currentUser, IDataScopeService dataScope, ISecretProtector protector, IEContractClient client,
    IDocumentPdfRenderer pdf, IUploadFileService upload, INotificationService notifications, IMediator mediator, ILogger<EContractService> logger)
{
    public async Task<EContractConfigDto?> GetConfigAsync(CancellationToken ct)
        => await ConfigAsync(false, ct) is not { } c ? null : new EContractConfigDto
        {
            Name = c.Name,
            ApiUrl = c.ApiUrl,
            ApiKey = protector.Mask(c.ApiKey),
            WebhookSecret = protector.Mask(c.WebhookSecret),
            IsActive = c.IsActive,
        };

    public async Task SaveConfigAsync(EContractConfigDto dto, CancellationToken ct)
    {
        EContractConfigEntity? config = await ConfigAsync(false, ct);
        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            throw new BusinessException("Vui lòng nhập tên nhà cung cấp.");
        }

        if (!Uri.TryCreate(dto.ApiUrl?.Trim(), UriKind.Absolute, out Uri? url) || url.Scheme is not ("http" or "https"))
        {
            throw new BusinessException("Địa chỉ API không hợp lệ.");
        }

        if (config is null)
        {
            db.EContractConfigEntities.Add(config = new EContractConfigEntity { CreatedBy = currentUser.UserId ?? Guid.Empty });
        }

        config.Name = dto.Name.Trim();
        config.ApiUrl = url.ToString().TrimEnd('/');
        config.ApiKey = protector.Resolve(dto.ApiKey, config.ApiKey) ?? string.Empty;
        config.WebhookSecret = protector.Resolve(dto.WebhookSecret, config.WebhookSecret) ?? string.Empty;
        if (config.ApiKey.Length == 0 || config.WebhookSecret.Length == 0)
        {
            throw new BusinessException("Cần cả khóa API và khóa kiểm tra thông báo.");
        }

        config.IsActive = dto.IsActive;
        config.UpdatedAt = DateTime.UtcNow;
        config.UpdatedBy = currentUser.UserId;
        await db.SaveChangesAsync(ct);
    }

    public async Task<(string FileName, byte[] Content)> PdfAsync(Guid id, CancellationToken ct)
    {
        ContractEntity contract = await LoadAsync(id, PermissionCodes.HrContractView, ct);
        return (FileName(contract), pdf.Render($"Hợp đồng {contract.Code}", ContractDocument.Fill(contract)));
    }

    public async Task SendAsync(Guid id, CancellationToken ct)
    {
        EContractConfigEntity config = await ConfigAsync(true, ct) ?? throw new BusinessException("Chưa cấu hình nhà cung cấp hợp đồng điện tử.");
        ContractEntity contract = await LoadAsync(id, PermissionCodes.HrContractSign, ct);
        if (contract.Status is not (ContractStatus.Draft or ContractStatus.PendingSign))
        {
            throw new BusinessException("Chỉ gửi ký hợp đồng đang ở trạng thái Nháp hoặc Chờ ký.");
        }

        if (contract.ESignRef is not null && ESignStatus.Waiting.Contains(contract.ESignStatus))
        {
            throw new BusinessException("Hợp đồng đã được gửi ký, đang chờ các bên ký.");
        }

        var employee = contract.Employee!;
        string email = string.IsNullOrWhiteSpace(employee.Email) ? employee.CompanyEmail ?? string.Empty : employee.Email;
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(employee.Phone))
        {
            throw new BusinessException("Nhân viên cần có email hoặc số điện thoại để nhận yêu cầu ký.");
        }

        if (string.IsNullOrWhiteSpace(employee.IdentityCard))
        {
            throw new BusinessException("Nhân viên chưa có số CCCD để nhà cung cấp xác thực danh tính.");
        }

        byte[] file = pdf.Render($"Hợp đồng {contract.Code}", ContractDocument.Fill(contract));
        EContractResult result;
        try
        {
            result = await client.SendAsync(Endpoint(config), new EContractRequest(
                contract.Id.ToString(), contract.Code, $"Hợp đồng lao động {contract.Code}", FileName(contract), Convert.ToBase64String(file),
                [
                    new("EMPLOYEE", employee.FullName ?? employee.Code, email, employee.Phone, employee.IdentityCard, employee.TaxCode),
                    new("COMPANY", contract.SignedByCompanyRepresentative ?? contract.Company?.LegalRepresentative ?? contract.Company?.Name ?? string.Empty,
                        contract.Company?.Email, contract.Company?.Hotline, null, contract.Company?.TaxCode),
                ]), ct);
        }
        catch (EContractException e)
        {
            logger.LogWarning(e, "Gửi ký hợp đồng {Code} bị lỗi.", contract.Code);
            throw new BusinessException(e.Message, e);
        }

        if (string.IsNullOrWhiteSpace(result.Id))
        {
            throw new BusinessException("Nhà cung cấp eContract không trả mã hồ sơ.");
        }

        contract.ESignRef = result.Id;
        contract.ESignUrl = WebUrl(result.SignUrl);
        contract.ESignStatus = ESignStatus.Sent;
        contract.ESignSentAt = DateTime.UtcNow;
        contract.ESignMessage = null;
        contract.Status = ContractStatus.PendingSign;
        contract.UpdatedAt = DateTime.UtcNow;
        contract.UpdatedBy = currentUser.UserId;
        await db.SaveChangesAsync(ct);
        await notifications.CreateNotifyForEmployeeAsync(employee.Id, "Bạn có hợp đồng cần ký", $"Hợp đồng {contract.Code} đã được gửi tới {(email.Length > 0 ? email : employee.Phone)} để bạn ký điện tử.",
            NotificationType.Contract, NotificationSeverity.Info, contract.ESignUrl, "CONTRACT", contract.Id, currentUser.UserId, ct);
    }

    /// <summary>Hỏi lại nhà cung cấp, dùng khi thông báo tự động bị lỡ.</summary>
    public async Task RefreshAsync(Guid id, CancellationToken ct)
    {
        EContractConfigEntity config = await ConfigAsync(true, ct) ?? throw new BusinessException("Chưa cấu hình nhà cung cấp hợp đồng điện tử.");
        ContractEntity contract = await LoadAsync(id, PermissionCodes.HrContractSign, ct);
        if (contract.ESignRef is null)
        {
            throw new BusinessException("Hợp đồng này chưa gửi ký điện tử.");
        }

        try
        {
            await ApplyAsync(contract, await client.GetAsync(Endpoint(config), contract.ESignRef, ct), ct);
        }
        catch (EContractException e)
        {
            throw new BusinessException(e.Message, e);
        }
    }

    /// <summary>Thông báo của nhà cung cấp. Chữ ký là HMAC-SHA256 dạng hex của nguyên nội dung.</summary>
    public async Task ReceiveAsync(byte[] body, string? signature, CancellationToken ct)
    {
        EContractConfigEntity? config = await ConfigAsync(true, ct);
        if (config is null || !Valid(body, signature, protector.Unprotect(config.WebhookSecret)))
        {
            throw AppException.Unauthorized("Chữ ký không đúng.");
        }

        EContractResult result;
        try
        {
            result = JsonSerializer.Deserialize<EContractResult>(body, JsonSerializerOptions.Web) ?? new EContractResult();
        }
        catch (JsonException)
        {
            throw AppException.BadRequest("Nội dung không đúng định dạng.");
        }

        ContractEntity contract = string.IsNullOrEmpty(result.Id) ? throw AppException.BadRequest("Thiếu mã hồ sơ.")
            : await db.ContractEntities.Include(x => x.Employee).FirstOrDefaultAsync(x => x.ESignRef == result.Id && !x.IsDeleted, ct)
                ?? throw AppException.NotFound("Không có hợp đồng ứng với mã hồ sơ này.");
        await ApplyAsync(contract, result, ct);
    }

    /// <summary>Ghi tay kết quả khi công ty ký trên trang của nhà cung cấp, hoặc bổ sung mã định danh cho hợp đồng đã ký.</summary>
    public async Task RecordAsync(RecordESignRequest request, CancellationToken ct)
    {
        ContractEntity contract = await LoadAsync(request.Id, PermissionCodes.HrContractSign, ct);
        string nationalId = request.NationalId?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!NationalIdRegex().IsMatch(nationalId))
        {
            throw new BusinessException("Mã định danh gồm một chữ A, B hoặc C và 12 chữ số.");
        }

        if (await db.ContractEntities.AnyAsync(x => x.NationalId == nationalId && x.Id != contract.Id && !x.IsDeleted, ct))
        {
            throw new BusinessException("Mã định danh này đã gắn với hợp đồng khác.");
        }

        if (!string.IsNullOrWhiteSpace(request.FileUrl) && WebUrl(request.FileUrl) is null)
        {
            throw new BusinessException("Địa chỉ file không hợp lệ.");
        }

        if (contract.Status is ContractStatus.Draft or ContractStatus.PendingSign)
        {
            await mediator.Send(new SignContractCommand { Id = contract.Id, SignDate = request.SignDate, FileUrl = request.FileUrl }, ct);
            contract.ESignStatus = ESignStatus.Signed;
        }
        else if (WebUrl(request.FileUrl) is { } url)
        {
            contract.FileUrl = url;
        }

        contract.NationalId = nationalId;
        contract.UpdatedAt = DateTime.UtcNow;
        contract.UpdatedBy = currentUser.UserId;
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyAsync(ContractEntity contract, EContractResult result, CancellationToken ct)
    {
        string? status = result.Status?.Trim().ToUpperInvariant();
        if (NationalIdRegex().IsMatch(result.NationalId?.Trim() ?? string.Empty))
        {
            // Mã thường về sau lúc ký xong, nên nhận cả khi hợp đồng đã hiệu lực
            contract.NationalId = result.NationalId!.Trim();
        }

        bool waiting = contract.Status == ContractStatus.PendingSign && contract.ESignStatus != ESignStatus.Signed;
        if (waiting && status is not null && ESignStatus.Results.Contains(status))
        {
            contract.ESignMessage = result.Message is { Length: > 500 } m ? m[..500] : result.Message;
            if (status == ESignStatus.Signed)
            {
                contract.FileUrl = WebUrl(result.SignedFileUrl) ?? await StoreAsync(contract, result.SignedFileBase64, ct) ?? contract.FileUrl;
                try
                {
                    await mediator.Send(new SignContractCommand { Id = contract.Id, SignDate = result.SignedAt?.ToUniversalTime().Date }, ct);
                    contract.ESignStatus = status;
                }
                catch (BusinessException e)
                {
                    // Ví dụ nhân viên còn hợp đồng khác đang hiệu lực: giữ bản đã ký, để nhân sự xử lý rồi bấm cập nhật lại
                    contract.ESignMessage = $"Hai bên đã ký nhưng chưa kích hoạt được: {e.Message}";
                }
            }
            else
            {
                contract.ESignStatus = status;
            }

            if (status != ESignStatus.Partial)
            {
                bool ok = contract.ESignStatus == ESignStatus.Signed;
                await notifications.NotifyAdminsAsync(ok ? "Hợp đồng đã ký xong" : "Hợp đồng ký điện tử cần xem lại",
                    ok ? $"Hợp đồng {contract.Code} của {contract.Employee?.FullName} đã được hai bên ký." : $"Hợp đồng {contract.Code}: {contract.ESignMessage ?? status}",
                    NotificationType.Contract, ok ? NotificationSeverity.Success : NotificationSeverity.Warning,
                    $"/human-resource/contract/detail/{contract.Id}", "CONTRACT", contract.Id, contract.CompanyId, cancellationToken: ct);
            }
        }

        contract.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task<string?> StoreAsync(ContractEntity contract, string? base64, CancellationToken ct)
    {
        byte[] buffer = new byte[(base64?.Length ?? 0) * 3 / 4];
        if (string.IsNullOrEmpty(base64) || !Convert.TryFromBase64String(base64, buffer, out int length))
        {
            return null;
        }

        var file = await upload.UploadDocumentAsync(
            new UploadFileInput { Buffer = buffer[..length], Length = length, FileName = FileName(contract), ContentType = "application/pdf" }, "contracts", ct);
        return file.FileUrl;
    }

    private async Task<ContractEntity> LoadAsync(Guid id, string permission, CancellationToken ct)
    {
        IQueryable<ContractEntity> query = await db.ContractEntities.Where(x => x.Id == id && !x.IsDeleted)
            .ApplyContractDataScopeAsync(dataScope, permission, ct);
        return await query.Include(x => x.Employee).Include(x => x.Company).Include(x => x.Branch).Include(x => x.ContractType)
            .Include(x => x.Position).ThenInclude(x => x!.PositionMaster).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Không tìm thấy hợp đồng.");
    }

    private Task<EContractConfigEntity?> ConfigAsync(bool activeOnly, CancellationToken ct)
        => db.EContractConfigEntities.Where(x => !x.IsDeleted && (!activeOnly || x.IsActive)).OrderBy(x => x.CreatedAt).FirstOrDefaultAsync(ct);

    private EContractEndpoint Endpoint(EContractConfigEntity config) => new(config.ApiUrl, protector.Unprotect(config.ApiKey));

    private static bool Valid(byte[] body, string? signature, string secret)
    {
        string expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));
        return signature is not null
            && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant()));
    }

    private static string FileName(ContractEntity contract) => $"{UnsafeRegex().Replace(contract.Code, "-")}.pdf";
    private static string? WebUrl(string? value) => Uri.TryCreate(value?.Trim(), UriKind.Absolute, out Uri? url) && url.Scheme is "http" or "https" ? url.ToString() : null;

    [GeneratedRegex(@"^[ABC]\d{12}$")]
    private static partial Regex NationalIdRegex();

    [GeneratedRegex(@"[^A-Za-z0-9_\-]+")]
    private static partial Regex UnsafeRegex();
}
