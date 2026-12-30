using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace HrmApi.Application.Features.Core;

public sealed record CustomFieldOption(string Value, string? Label);

public sealed class CustomField
{
    public string Code { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;

    /// <summary>text, textarea, number, money, date, bool, select, multiselect, email, phone, url.</summary>
    public string Type { get; set; } = "text";
    public bool Required { get; set; }

    /// <summary>Danh sách chuỗi, hoặc danh sách { value, label }.</summary>
    public JsonElement? Options { get; set; }
    public decimal? Min { get; set; }
    public decimal? Max { get; set; }
    public int? MaxLength { get; set; }
    public string? Help { get; set; }
    public string? Section { get; set; }
    public int SortOrder { get; set; }
    public bool ShowInList { get; set; }
    public bool IsActive { get; set; } = true;

    public IReadOnlyList<CustomFieldOption> Choices() => Options is not { ValueKind: JsonValueKind.Array } list ? []
        : [.. list.EnumerateArray().Select(o => o.ValueKind == JsonValueKind.Object
            ? new CustomFieldOption(o.GetProperty("value").ToString(), o.TryGetProperty("label", out var label) ? label.ToString() : null)
            : new CustomFieldOption(o.ToString(), null))];
}

public sealed record CustomFieldDto(
    string Code, string Label, string Type, bool Required, IReadOnlyList<CustomFieldOption> Options, decimal? Min, decimal? Max, int? MaxLength, string? Help, string? Section);

public static class CustomEntities
{
    public const string Employee = "employee";
    public const string Candidate = "candidate";
    public static readonly IReadOnlyList<string> All = [Employee, Candidate];
}

/// <summary>Core giữ định nghĩa trường, HRM giữ giá trị trong cột <c>custom_data</c>.</summary>
public sealed partial class CustomFieldService(ICoreClient core, CoreOptions options, CustomFieldCache cache, ILogger<CustomFieldService> logger)
{
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);

    /// <summary>Các trường đang dùng, theo thứ tự hiện trên form. Chưa nối Core thì trống.</summary>
    public async Task<IReadOnlyList<CustomFieldDto>> GetAsync(string? entity, CancellationToken ct) =>
        [.. (await LoadAsync(CustomEntities.All.Contains(entity) ? entity! : throw AppException.BadRequest("Loại dữ liệu này không có trường tùy chỉnh."), ct)).Where(f => f.IsActive).OrderBy(f => f.SortOrder)
            .Select(f => new CustomFieldDto(f.Code, f.Label, f.Type, f.Required, f.Choices(), f.Min, f.Max, f.MaxLength, f.Help, f.Section))];

    /// <summary>Kiểm tra giá trị nhập và trộn với giá trị cũ. Trả nguyên giá trị cũ khi form không gửi phần này.</summary>
    public async Task<string?> ApplyAsync(string entity, Dictionary<string, JsonElement>? values, string? current, CancellationToken ct)
    {
        if (values is null || !options.Enabled)
        {
            return current;
        }

        var fields = await LoadAsync(entity, ct);
        var result = current is null ? [] : JsonNode.Parse(current)!.AsObject();
        foreach (var field in fields.Where(f => f.IsActive))
        {
            var value = values.TryGetValue(field.Code, out var given) ? Clean(field, given) : null;
            if (value is null && field.Required)
            {
                throw AppException.BadRequest($"Vui lòng nhập {field.Label}.");
            }

            // Trường đã ngừng dùng không nằm trong vòng lặp nên giá trị cũ còn nguyên
            if (value is null)
            {
                result.Remove(field.Code);
            }
            else
            {
                result[field.Code] = value;
            }
        }

        return result.Count > 0 ? result.ToJsonString() : null;
    }

    private async Task<IReadOnlyList<CustomField>> LoadAsync(string entity, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            return [];
        }

        if (cache.Entries.TryGetValue(entity, out var cached) && DateTimeOffset.UtcNow - cached.At < CacheTime)
        {
            return cached.Fields;
        }

        try
        {
            var json = await core.SendAsync(HttpMethod.Get, $"api/module/custom-fields?entity={entity}", null, ct);
            var fields = json.GetProperty("fields").Deserialize<List<CustomField>>(JsonSerializerOptions.Web)!;
            cache.Entries[entity] = (DateTimeOffset.UtcNow, fields);
            return fields;
        }
        catch (Exception e) when (e is CoreUnavailableException or JsonException or KeyNotFoundException)
        {
            logger.LogWarning("Không đọc được trường tùy chỉnh từ Core: {Error}", e.Message);

            // Core không trả lời thì dùng bản cũ, và chờ thêm một lượt rồi mới hỏi lại
            var fields = cached.Fields ?? [];
            cache.Entries[entity] = (DateTimeOffset.UtcNow - CacheTime + TimeSpan.FromSeconds(30), fields);
            return fields;
        }
    }

    private static JsonNode? Clean(CustomField field, JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined || value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()))
        {
            return null;
        }

        AppException Wrong(string rule) => AppException.BadRequest($"{field.Label} {rule}.");
        switch (field.Type)
        {
            case "number" or "money":
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var number))
                {
                    throw Wrong("phải là số");
                }

                return field.Min is { } min && number < min ? throw Wrong($"không được nhỏ hơn {min:0.######}")
                    : field.Max is { } max && number > max ? throw Wrong($"không được lớn hơn {max:0.######}") : JsonValue.Create(number);
            case "bool":
                return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? JsonValue.Create(value.GetBoolean()) : throw Wrong("phải là có hoặc không");
            case "multiselect":
                if (value.ValueKind != JsonValueKind.Array)
                {
                    throw Wrong("phải là danh sách");
                }

                var picked = value.EnumerateArray().Select(v => v.ToString()).Distinct().ToList();
                return picked.Count == 0 ? null : picked.Except(field.Choices().Select(c => c.Value)).Any() ? throw Wrong("có lựa chọn không hợp lệ")
                    : new JsonArray([.. picked.Select(p => (JsonNode?)JsonValue.Create(p))]);
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw Wrong("không đúng kiểu dữ liệu");
        }

        var text = value.GetString()!.Trim();
        if (text.Length > (field.MaxLength ?? 4000))
        {
            throw Wrong($"tối đa {field.MaxLength ?? 4000} ký tự");
        }

        var valid = field.Type switch
        {
            "date" => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "select" => field.Choices().Any(c => c.Value == text),
            "email" => EmailRegex().IsMatch(text),
            "phone" => PhoneRegex().IsMatch(text),
            "url" => Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "http" or "https",
            _ => true,
        };
        return valid ? JsonValue.Create(text) : throw Wrong("không hợp lệ");
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"^\+?[0-9 .\-()]{6,20}$")]
    private static partial Regex PhoneRegex();
}

/// <summary>Đệm định nghĩa trường, dùng chung cho mọi yêu cầu.</summary>
public sealed class CustomFieldCache
{
    public System.Collections.Concurrent.ConcurrentDictionary<string, (DateTimeOffset At, IReadOnlyList<CustomField> Fields)> Entries { get; } = new();
}
