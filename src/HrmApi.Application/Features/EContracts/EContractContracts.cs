using System.Text.Json;
using System.Text.Json.Serialization;

namespace HrmApi.Application.Features.EContracts;

public sealed record EContractSigner(string Role, string Name, string? Email, string? Phone, string? IdentityNumber, string? TaxCode);

public sealed record EContractRequest(string Reference, string Code, string Title, string FileName, string ContentBase64, IReadOnlyList<EContractSigner> Signers);

/// <summary>Kết quả từ nhà cung cấp: trả lời khi gửi, khi hỏi trạng thái, và nội dung thông báo gửi về.</summary>
public sealed class EContractResult
{
    public string? Id { get; set; }

    /// <summary>SENT, PARTIAL, SIGNED, DECLINED, EXPIRED hoặc FAILED.</summary>
    public string? Status { get; set; }
    public string? SignUrl { get; set; }
    public DateTime? SignedAt { get; set; }
    public string? NationalId { get; set; }
    public string? SignedFileUrl { get; set; }
    public string? SignedFileBase64 { get; set; }
    public string? Message { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Other { get; set; }
}

public sealed record EContractEndpoint(string ApiUrl, string ApiKey);

/// <summary>Gọi cầu nối eContract. Lỗi thì ném EContractException kèm câu đọc được.</summary>
public interface IEContractClient
{
    Task<EContractResult> SendAsync(EContractEndpoint endpoint, EContractRequest request, CancellationToken ct);
    Task<EContractResult> GetAsync(EContractEndpoint endpoint, string id, CancellationToken ct);
}

public sealed class EContractException(string message, Exception? inner = null) : Exception(message, inner);
