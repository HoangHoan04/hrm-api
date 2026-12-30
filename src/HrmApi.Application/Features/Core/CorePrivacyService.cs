using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.AuditLog;
using HrmApi.Domain.Entities.Recruitment;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Core;

public sealed class PrivacyFindRequest
{
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? IdNumber { get; set; }
}

public sealed record PrivacyItem(
    string Category, string CategoryName, string RecordId, string Label, IReadOnlyDictionary<string, string?> Data, bool CanErase, string? KeepReason);

public sealed record PrivacyItemList(IReadOnlyList<PrivacyItem> Items);

public sealed class PrivacyExecuteRequest
{
    public string? RequestId { get; set; }
    public string? Action { get; set; }
    public List<PrivacyRecord> Records { get; set; } = [];
}

public sealed record PrivacyRecord(string? Category, string? RecordId);

public sealed record PrivacyResult(string? RecordId, bool Ok, string Message);

public sealed record PrivacyResultList(IReadOnlyList<PrivacyResult> Results);

/// <summary>
/// Tìm và ẩn danh dữ liệu cá nhân theo yêu cầu do Core quản lý. Hồ sơ ứng viên xóa được; hồ sơ lao động, lương, bảo hiểm phải lưu theo luật.
/// Nhật ký chỉ ghi là đã xử lý mục nào, không chép lại giá trị vừa xóa.
/// </summary>
public sealed class CorePrivacyService(IApplicationDbContext db)
{
    private const string Hidden = "Đã ẩn danh";
    private const string Candidates = "CANDIDATE";
    private const string Employees = "EMPLOYEE";
    private const string Dependents = "DEPENDENT";
    private const string EmployeeKeep = "Hồ sơ lao động, bảng lương, thuế và bảo hiểm phải lưu theo quy định.";
    private const string HiredKeep = "Ứng viên đã thành nhân viên nên hồ sơ thuộc hồ sơ lao động.";

    public async Task<PrivacyItemList> FindAsync(PrivacyFindRequest request, CancellationToken ct)
    {
        string? email = request.Email?.Trim().ToLowerInvariant() is { Length: > 0 } e ? e : null;
        string? number = request.IdNumber?.Trim() is { Length: > 0 } n ? n : null;
        List<string> phones = Phones(request.Phone);
        List<PrivacyItem> items = [];
        if (email == null && number == null && phones.Count == 0)
        {
            return new PrivacyItemList(items);
        }

        items.AddRange((await db.CandidateEntities.AsNoTracking()
            .Where(c => (email != null && c.Email!.ToLower() == email) || phones.Contains(c.Phone!.Replace(" ", "").Replace(".", "").Replace("-", ""))).OrderBy(c => c.Code).ToListAsync(ct))
            .Select(c => new PrivacyItem(Candidates, "Ứng viên", c.Id.ToString(), $"{c.Code} {c.FullName}", new Dictionary<string, string?>
            {
                ["Họ tên"] = c.FullName,
                ["Email"] = c.Email,
                ["Điện thoại"] = c.Phone,
                ["Ngày sinh"] = c.DateOfBirth?.ToString("dd/MM/yyyy"),
                ["Tệp CV"] = c.CvUrl,
                ["Ghi chú"] = c.Notes,
            }, c.EmployeeId == null, c.EmployeeId == null ? null : HiredKeep)));

        items.AddRange((await db.EmployeeEntities.AsNoTracking()
            .Where(x => (email != null && (x.Email.ToLower() == email || x.CompanyEmail!.ToLower() == email)) || (number != null && x.IdentityCard == number)
                || phones.Contains(x.Phone.Replace(" ", "").Replace(".", "").Replace("-", "")) || phones.Contains(x.SecondaryPhone!.Replace(" ", "").Replace(".", "").Replace("-", "")))
            .OrderBy(x => x.Code).ToListAsync(ct))
            .Select(x => new PrivacyItem(Employees, "Nhân viên", x.Id.ToString(), $"{x.Code} {x.FullName ?? $"{x.LastName} {x.FirstName}"}", new Dictionary<string, string?>
            {
                ["Họ tên"] = x.FullName ?? $"{x.LastName} {x.FirstName}",
                ["Ngày sinh"] = x.DayOfBirth.ToString("dd/MM/yyyy"),
                ["Số giấy tờ"] = x.IdentityCard,
                ["Email cá nhân"] = x.Email,
                ["Email công ty"] = x.CompanyEmail,
                ["Điện thoại"] = x.Phone,
                ["Địa chỉ thường trú"] = x.PermanentAddress,
                ["Địa chỉ hiện tại"] = x.NowAddress,
                ["Mã số thuế"] = x.TaxCode,
                ["Số bảo hiểm xã hội"] = x.SocialInsuranceNumber,
                ["Tài khoản ngân hàng"] = x.BankAccountNumber,
            }, false, EmployeeKeep)));

        if (number != null)
        {
            items.AddRange((await db.EmployeeDependentEntities.AsNoTracking().Where(d => d.IdentityNumber == number).ToListAsync(ct))
                .Select(d => new PrivacyItem(Dependents, "Người phụ thuộc", d.Id.ToString(), d.FullName, new Dictionary<string, string?>
                {
                    ["Họ tên"] = d.FullName,
                    ["Quan hệ"] = d.Relationship,
                    ["Ngày sinh"] = d.DayOfBirth?.ToString("dd/MM/yyyy"),
                    ["Số giấy tờ"] = d.IdentityNumber,
                    ["Mã số thuế"] = d.TaxCode,
                }, false, "Dùng để tính giảm trừ gia cảnh, phải lưu cùng hồ sơ thuế.")));
        }

        return new PrivacyItemList(items);
    }

    public async Task<PrivacyResultList> ExecuteAsync(PrivacyExecuteRequest request, CancellationToken ct)
    {
        bool erase = request.Action switch
        {
            "ERASE" => true,
            "RESTRICT" => false,
            _ => throw AppException.BadRequest("Hành động không hợp lệ."),
        };
        List<PrivacyResult> results = [];
        foreach (PrivacyRecord record in request.Records)
        {
            (bool ok, string message) = !Guid.TryParse(record.RecordId, out Guid id) ? (false, "Không tìm thấy dữ liệu.") : record.Category switch
            {
                Candidates => await CandidateAsync(id, erase, request.RequestId, ct),
                Employees or Dependents => (false, EmployeeKeep),
                _ => (false, "Loại dữ liệu này không có ở HRM."),
            };
            results.Add(new PrivacyResult(record.RecordId, ok, message));
        }

        return new PrivacyResultList(results);
    }

    private async Task<(bool, string)> CandidateAsync(Guid id, bool erase, string? requestId, CancellationToken ct)
    {
        CandidateEntity? candidate = await db.CandidateEntities.Include(c => c.Interviews).ThenInclude(i => i.Evaluations).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (candidate == null)
        {
            return (false, "Không tìm thấy hồ sơ ứng viên.");
        }

        if (candidate.EmployeeId != null)
        {
            return (false, HiredKeep);
        }

        if (candidate.Status is not (CandidateStatus.Rejected or CandidateStatus.Withdrawn))
        {
            candidate.Status = CandidateStatus.Withdrawn;
        }

        string? file = candidate.CvUrl;
        if (erase)
        {
            (candidate.FullName, candidate.Email, candidate.Phone, candidate.Gender, candidate.DateOfBirth, candidate.CvUrl, candidate.Notes) = (Hidden, null, null, null, null, null, null);
            foreach (InterviewScheduleEntity interview in candidate.Interviews)
            {
                interview.Notes = null;
                interview.Evaluations.ForEach(e => e.Comment = null);
            }

            // Nhật ký cũ của hồ sơ này còn chép tên và liên hệ
            _ = await db.ActionLogEntities.Where(l => l.EntityId == id).ExecuteUpdateAsync(s => s.SetProperty(l => l.OldValue, (string?)null).SetProperty(l => l.NewValue, (string?)null), ct);
        }

        candidate.UpdatedAt = DateTime.UtcNow;
        _ = db.ActionLogEntities.Add(new ActionLogEntity
        {
            CreatedByCode = "CORE",
            CreatedByName = "Core Platform",
            ActionType = nameof(ActionType.UPDATE),
            EntityId = id,
            EntityName = "Candidate",
            CreatedNote = $"{(erase ? "Ẩn danh" : "Hạn chế xử lý")} theo yêu cầu dữ liệu cá nhân {requestId}",
        });
        _ = await db.SaveChangesAsync(ct);
        return (true, !erase ? "Đã dừng xử lý hồ sơ ứng tuyển này."
            : string.IsNullOrWhiteSpace(file) ? Hidden : $"{Hidden}. Đã gỡ liên kết tới tệp CV, còn tệp gốc phải xóa ở nơi lưu tệp: {file}");
    }

    /// <summary>Các cách viết của cùng một số, để khớp dù hồ sơ lưu theo cách nào.</summary>
    private static List<string> Phones(string? phone)
    {
        string digits = new([.. (phone ?? string.Empty).Where(char.IsAsciiDigit)]);
        if (digits.Length < 8)
        {
            return [];
        }

        string local = digits.StartsWith("84", StringComparison.Ordinal) ? digits[2..] : digits.TrimStart('0');
        return [$"0{local}", $"84{local}", $"+84{local}"];
    }
}
