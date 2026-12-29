using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HrmApi.Application.Common.Helpers
{
    /// <summary>Điền biến {{title}}, {{content}}, {{employeeName}}, {{employeeCode}}, {{date}} vào mẫu thông báo.</summary>
    public static partial class NotificationTemplateRenderer
    {
        public static string Render(string template, IReadOnlyDictionary<string, string> values, bool html = false)
        {
            return VariablePattern().Replace(template, m =>
                values.TryGetValue(m.Groups[1].Value, out string? value) ? (html ? WebUtility.HtmlEncode(value) : value) : string.Empty);
        }

        /// <summary>Điền biến vào từng tham số của mẫu ZNS, trả về JSON để lưu vào hàng đợi.</summary>
        public static string RenderZalo(string template, IReadOnlyDictionary<string, string> values)
        {
            Dictionary<string, string> data = ParseZaloData(template) ?? [];
            return JsonSerializer.Serialize(data.ToDictionary(x => x.Key, x => Render(x.Value, values)));
        }

        public static Dictionary<string, string>? ParseZaloData(string? template)
        {
            try
            {
                return JsonSerializer.Deserialize<Dictionary<string, string>>(template ?? string.Empty);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
        private static partial Regex VariablePattern();
    }
}
