using System.Globalization;
using System.Text.RegularExpressions;
using HrmApi.Domain.Entities.Contract;

namespace HrmApi.Application.Features.EContracts;

/// <summary>Điền dữ liệu hợp đồng vào nội dung mẫu.</summary>
public static partial class ContractDocument
{
    /// <summary>Mẫu có sẵn, đủ các mục ở khoản 1 Điều 21 Bộ luật Lao động 2019. Nên để người phụ trách pháp lý xem lại trước khi dùng.</summary>
    public const string DefaultTemplate = """
        > CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM
        > Độc lập - Tự do - Hạnh phúc

        # HỢP ĐỒNG LAO ĐỘNG
        > Số: {{so_hop_dong}}

        Hôm nay, ngày {{ngay_lap}}, chúng tôi gồm:

        ## Bên A (người sử dụng lao động): {{ten_cong_ty}}
        Địa chỉ: {{dia_chi_cong_ty}}
        Mã số thuế: {{ma_so_thue_cong_ty}}
        Người đại diện: {{nguoi_dai_dien}}. Chức danh: {{chuc_danh_dai_dien}}

        ## Bên B (người lao động): {{ho_ten}}
        Ngày sinh: {{ngay_sinh}}. Giới tính: {{gioi_tinh}}
        Nơi cư trú: {{dia_chi}}
        Số CCCD: {{cccd}}, cấp ngày {{ngay_cap}} tại {{noi_cap}}

        ## Điều 1. Công việc và địa điểm làm việc
        Loại hợp đồng: {{loai_hop_dong}}
        Chức danh: {{chuc_danh}}
        Công việc phải làm: {{mo_ta_cong_viec}}
        Địa điểm làm việc: {{dia_diem}}

        ## Điều 2. Thời hạn hợp đồng
        Từ ngày {{ngay_bat_dau}} đến {{ngay_ket_thuc}}

        ## Điều 3. Tiền lương
        Lương theo công việc, chức danh: {{luong_co_ban}} đồng/tháng
        Phụ cấp và các khoản bổ sung: {{phu_cap}} đồng/tháng
        Hình thức trả lương: {{hinh_thuc_tra_luong}}. Kỳ hạn trả lương: hằng tháng
        Chế độ nâng bậc, nâng lương: theo quy chế của công ty

        ## Điều 4. Thời giờ làm việc, nghỉ ngơi
        Thời giờ làm việc: {{gio_lam_tuan}} giờ/tuần
        Nghỉ hằng năm: {{ngay_phep}} ngày/năm, nghỉ lễ, tết theo Bộ luật Lao động

        ## Điều 5. Bảo hộ lao động, bảo hiểm và đào tạo
        Trang bị bảo hộ lao động theo yêu cầu công việc
        Bảo hiểm xã hội, bảo hiểm y tế, bảo hiểm thất nghiệp: hai bên đóng theo quy định, trên mức lương {{luong_dong_bao_hiem}} đồng/tháng
        Đào tạo, bồi dưỡng, nâng cao trình độ: theo quy chế của công ty

        ## Điều 6. Điều khoản chung
        Những việc hợp đồng này chưa nêu thì theo thỏa ước lao động tập thể, nội quy của công ty và pháp luật lao động.
        Hợp đồng được giao kết bằng phương tiện điện tử hoặc lập thành hai bản, mỗi bên giữ một bản.

        [ký] NGƯỜI LAO ĐỘNG | NGƯỜI SỬ DỤNG LAO ĐỘNG
        """;

    public static readonly IReadOnlyDictionary<string, string> Fields = new Dictionary<string, string>
    {
        ["so_hop_dong"] = "Số hợp đồng",
        ["loai_hop_dong"] = "Loại hợp đồng",
        ["ngay_lap"] = "Ngày lập",
        ["ngay_bat_dau"] = "Ngày bắt đầu",
        ["ngay_ket_thuc"] = "Ngày kết thúc",
        ["ngay_het_thu_viec"] = "Ngày hết thử việc",
        ["chuc_danh"] = "Chức danh",
        ["mo_ta_cong_viec"] = "Mô tả công việc",
        ["dia_diem"] = "Địa điểm làm việc",
        ["gio_lam_tuan"] = "Số giờ làm mỗi tuần",
        ["ngay_phep"] = "Số ngày phép năm",
        ["luong_co_ban"] = "Lương cơ bản",
        ["phu_cap"] = "Phụ cấp",
        ["luong_dong_bao_hiem"] = "Lương đóng bảo hiểm",
        ["hinh_thuc_tra_luong"] = "Hình thức trả lương",
        ["ten_cong_ty"] = "Tên công ty",
        ["dia_chi_cong_ty"] = "Địa chỉ công ty",
        ["ma_so_thue_cong_ty"] = "Mã số thuế công ty",
        ["nguoi_dai_dien"] = "Người đại diện",
        ["chuc_danh_dai_dien"] = "Chức danh người đại diện",
        ["ho_ten"] = "Họ tên nhân viên",
        ["ma_nhan_vien"] = "Mã nhân viên",
        ["ngay_sinh"] = "Ngày sinh",
        ["gioi_tinh"] = "Giới tính",
        ["dia_chi"] = "Nơi cư trú",
        ["cccd"] = "Số CCCD",
        ["ngay_cap"] = "Ngày cấp CCCD",
        ["noi_cap"] = "Nơi cấp CCCD",
    };

    private const string Blank = "........................";

    public static string Fill(ContractEntity c)
    {
        var e = c.Employee;
        string? Value(string key) => key switch
        {
            "so_hop_dong" => c.Code,
            "loai_hop_dong" => c.ContractType?.Name,
            "ngay_lap" => Date(c.SignDate ?? c.StartDate),
            "ngay_bat_dau" => Date(c.StartDate),
            "ngay_ket_thuc" => c.EndDate is null ? "không xác định thời hạn" : Date(c.EndDate),
            "ngay_het_thu_viec" => Date(c.ProbationEndDate),
            "chuc_danh" => c.JobTitle ?? c.Position?.PositionMaster?.Name,
            "mo_ta_cong_viec" => c.JobDescription ?? "theo phân công và bản mô tả công việc của chức danh",
            "dia_diem" => c.WorkingLocation ?? c.Branch?.Address ?? c.Company?.Address,
            "gio_lam_tuan" => c.WorkingHoursPerWeek?.ToString("0.##", CultureInfo.InvariantCulture) ?? "48",
            "ngay_phep" => (c.AnnualLeaveDays ?? 12).ToString(CultureInfo.InvariantCulture),
            "luong_co_ban" => Money(c.BasicSalary),
            "phu_cap" => Money(c.Allowance ?? 0),
            "luong_dong_bao_hiem" => Money(c.InsuranceSalary ?? c.BasicSalary),
            "hinh_thuc_tra_luong" => c.PaymentMethod ?? "chuyển khoản",
            "ten_cong_ty" => c.Company?.Name,
            "dia_chi_cong_ty" => c.Company?.Address,
            "ma_so_thue_cong_ty" => c.Company?.TaxCode,
            "nguoi_dai_dien" => c.SignedByCompanyRepresentative ?? c.Company?.LegalRepresentative,
            "chuc_danh_dai_dien" => c.Company?.LegalRepresentativePosition,
            "ho_ten" => e?.FullName,
            "ma_nhan_vien" => e?.Code,
            "ngay_sinh" => Date(e?.DayOfBirth),
            "gioi_tinh" => e?.Gender?.ToUpperInvariant() switch { "MALE" => "Nam", "FEMALE" => "Nữ", null or "" => null, _ => "Khác" },
            "dia_chi" => e?.PermanentAddress ?? e?.NowAddress,
            "cccd" => e?.IdentityCard,
            "ngay_cap" => Date(e?.IssuanceDate),
            "noi_cap" => e?.PlaceOfIsssuance,
            _ => null,
        };
        string template = string.IsNullOrWhiteSpace(c.ContractType?.TemplateContent) ? DefaultTemplate : c.ContractType.TemplateContent;
        // Giá trị không được mang theo dòng mới, nếu không sẽ chen được đề mục vào văn bản
        return FieldRegex().Replace(template, m => Value(m.Groups[1].Value) is { } v && !string.IsNullOrWhiteSpace(v) ? v.ReplaceLineEndings(" ") : Blank);
    }

    /// <summary>Các chỗ điền không có trong danh sách, để báo khi lưu mẫu.</summary>
    public static IReadOnlyList<string> UnknownFields(string template)
        => [.. FieldRegex().Matches(template).Select(m => m.Groups[1].Value).Distinct().Where(k => !Fields.ContainsKey(k))];

    private static string? Date(DateTime? value) => value is { Year: > 1900 } d ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : null;
    private static string? Money(decimal? value) => value?.ToString("#,##0", CultureInfo.GetCultureInfo("vi-VN"));

    [GeneratedRegex(@"\{\{\s*([\w]+)\s*\}\}")]
    private static partial Regex FieldRegex();
}
