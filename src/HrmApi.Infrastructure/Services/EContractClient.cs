using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HrmApi.Application.Features.EContracts;

namespace HrmApi.Infrastructure.Services;

public sealed class EContractClient(HttpClient http) : IEContractClient
{
    public Task<EContractResult> SendAsync(EContractEndpoint endpoint, EContractRequest request, CancellationToken ct)
        => CallAsync(endpoint, new HttpRequestMessage(HttpMethod.Post, $"{endpoint.ApiUrl.TrimEnd('/')}/contracts") { Content = JsonContent.Create(request) }, ct);

    public Task<EContractResult> GetAsync(EContractEndpoint endpoint, string id, CancellationToken ct)
        => CallAsync(endpoint, new HttpRequestMessage(HttpMethod.Get, $"{endpoint.ApiUrl.TrimEnd('/')}/contracts/{Uri.EscapeDataString(id)}"), ct);

    private async Task<EContractResult> CallAsync(EContractEndpoint endpoint, HttpRequestMessage message, CancellationToken ct)
    {
        using (message)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.ApiKey);
            try
            {
                using HttpResponseMessage response = await http.SendAsync(message, ct);
                if (!response.IsSuccessStatusCode)
                {
                    string body = await response.Content.ReadAsStringAsync(ct);
                    throw new EContractException($"Nhà cung cấp eContract trả về lỗi {(int)response.StatusCode}: {body[..Math.Min(body.Length, 300)]}");
                }

                return await response.Content.ReadFromJsonAsync<EContractResult>(ct)
                    ?? throw new EContractException("Nhà cung cấp eContract không trả dữ liệu.");
            }
            catch (Exception e) when (e is HttpRequestException or JsonException || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
                throw new EContractException("Không gọi được nhà cung cấp eContract.", e);
            }
        }
    }
}
