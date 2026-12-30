using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Services;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Core;

public sealed record DatasetOption(string Value, string Label);

/// <param name="Type">text, number, money, date, datetime, bool, enum.</param>
public sealed record DatasetField(string Code, string Name, string Type, bool Groupable, bool Aggregatable, IReadOnlyList<DatasetOption>? Options = null);

public sealed record DatasetDto(string Code, string Name, string Description, IReadOnlyList<DatasetField> Fields);

public sealed record DatasetList(IReadOnlyList<DatasetDto> Datasets);

public sealed class DatasetQuery
{
    public List<string>? Select { get; set; }
    public List<DatasetGroup>? GroupBy { get; set; }
    public List<DatasetAggregate>? Aggregates { get; set; }
    public List<DatasetFilter>? Filters { get; set; }
    public List<DatasetSort>? Sort { get; set; }
    public int Limit { get; set; } = 100;
    public int Offset { get; set; }
}

public sealed record DatasetGroup(string? Field, string? Interval);

public sealed record DatasetAggregate(string? Field, string? Fn, string? As);

public sealed record DatasetFilter(string? Field, string? Op, JsonElement Value);

public sealed record DatasetSort(string? Field, string? Dir);

public sealed record DatasetColumn(string Code, string Name, string Type);

public sealed record DatasetResult(IReadOnlyList<DatasetColumn> Columns, IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, long Total);

/// <summary>Chạy câu lệnh chỉ đọc đã dựng sẵn; mọi giá trị nằm trong tham số.</summary>
public interface IReadOnlySql
{
    Task<List<Dictionary<string, object?>>> QueryAsync(string sql, IReadOnlyDictionary<string, object> parameters, CancellationToken ct);
}

/// <summary>
/// Bộ dữ liệu cho báo cáo tự tạo và trợ lý ở Core. Tên trường, phép tính, toán tử đều tra trong danh sách khai sẵn;
/// chỉ các chuỗi khai trong mã nguồn được ghép vào câu lệnh, còn giá trị luôn là tham số.
/// </summary>
public sealed partial class CoreDatasetService(IApplicationDbContext context, ICurrentUserService currentUser, IDataScopeService dataScope, IReadOnlySql sql)
{
    private const int MaxLimit = 5000;
    private const string TimeZone = "Asia/Ho_Chi_Minh";

    /// <param name="Sql">Biểu thức SQL trong phần nguồn.</param>
    private sealed record Field(string Code, string Name, string Type, string Sql, IReadOnlyList<DatasetOption>? Options = null)
    {
        public bool IsNumber => Type is "number" or "money";

        public bool IsDate => Type is "date" or "datetime";

        public DatasetField ToDto() => new(Code, Name, Type, !IsNumber, IsNumber, Options);
    }

    /// <param name="From">Phần FROM, có điều kiện WHERE sẵn hoặc không.</param>
    /// <param name="PerEmployee">Có cột nhân viên <c>e</c>, phải lọc theo phạm vi dữ liệu của quyền.</param>
    private sealed record Dataset(string Code, string Name, string Description, string Permission, string From, string Where, IReadOnlyList<Field> Fields, bool PerEmployee = true);

    private static readonly DatasetOption[] EmployeeStatusOptions =
    [
        new(EmployeeWorkStatus.Working, "Đang làm"), new(EmployeeWorkStatus.Probation, "Thử việc"), new(EmployeeWorkStatus.Official, "Chính thức"),
        new(EmployeeWorkStatus.OnLeave, "Tạm nghỉ"), new(EmployeeWorkStatus.Suspended, "Tạm hoãn"), new(EmployeeWorkStatus.Resigned, "Đã nghỉ việc"),
        new(EmployeeWorkStatus.Retired, "Nghỉ hưu"),
    ];

    private const string People = """
        "EmployeeEntities" e LEFT JOIN "DepartmentEntities" d ON d."Id" = e."DepartmentId" LEFT JOIN "BranchEntities" b ON b."Id" = e."BranchId"
        LEFT JOIN "PositionEntities" pp ON pp."Id" = e."PositionId" LEFT JOIN "PositionMasterEntities" p ON p."Id" = pp."PositionMasterId"
        """;

    /// <summary>Cột ngày lưu 00:00 UTC, đổi thẳng sang ngày để không lệch theo múi giờ của phiên CSDL.</summary>
    private static string Day(string column) => $"({column} AT TIME ZONE 'UTC')::date";

    private static readonly Field[] PeopleFields =
    [
        new("employeeCode", "Mã nhân viên", "text", "e.\"Code\""), new("employeeName", "Họ tên", "text", "COALESCE(e.\"FullName\", e.\"LastName\" || ' ' || e.\"FirstName\")"),
        new("departmentName", "Phòng ban", "text", "d.\"Name\""), new("branchName", "Chi nhánh", "text", "b.\"Name\""), new("positionName", "Vị trí", "text", "p.\"Name\""),
    ];

    private static readonly Dataset[] All =
    [
        new("employees", "Nhân viên", "Mỗi dòng là một nhân viên, gồm cả người đã nghỉ", PermissionCodes.HrEmployeeView, People, "NOT e.\"IsDeleted\"",
            [
                .. PeopleFields, new("status", "Trạng thái", "enum", "e.\"Status\"", EmployeeStatusOptions), new("gender", "Giới tính", "text", "e.\"Gender\""),
                new("contractType", "Loại hợp đồng", "text", "e.\"ContractType\""), new("joinDate", "Ngày vào làm", "date", Day("e.\"JoinDate\"")),
                new("resignationDate", "Ngày nghỉ việc", "date", Day("e.\"ResignationDate\"")), new("resignationReason", "Lý do nghỉ việc", "text", "e.\"ResignationReason\""),
            ]),
        new("timekeeping", "Công theo tháng", "Mỗi dòng là công tháng của một nhân viên", PermissionCodes.OperateTimekeepingView,
            "\"TimekeepingSummaryEntities\" t JOIN " + People.Replace("\"EmployeeEntities\" e", "\"EmployeeEntities\" e ON e.\"Id\" = t.\"EmployeeId\""), "NOT t.\"IsDeleted\" AND NOT e.\"IsDeleted\"",
            [
                new("month", "Tháng", "date", "make_date(t.\"Year\", t.\"Month\", 1)"), .. PeopleFields, new("paidDays", "Công hưởng lương", "number", "t.\"PaidDays\""),
                new("leaveDays", "Ngày nghỉ phép", "number", "t.\"LeaveDays\""), new("absentDays", "Ngày vắng", "number", "t.\"AbsentDays\""),
                new("lateDays", "Ngày đi muộn", "number", "t.\"LateDays\""), new("lateMinutes", "Phút đi muộn", "number", "t.\"TotalLateMinutes\""),
                new("workedHours", "Giờ làm", "number", "ROUND(t.\"TotalWorkedMinutes\" / 60.0, 2)"), new("overtimeHours", "Giờ tăng ca", "number", "ROUND(t.\"TotalOtMinutes\" / 60.0, 2)"),
            ]),
        new("leaves", "Đơn nghỉ phép", "Mỗi dòng là một đơn nghỉ", PermissionCodes.OperateLeaveView,
            "\"RegisterDayOffEntities\" t LEFT JOIN \"DayOffConfigEntities\" c ON c.\"Id\" = t.\"DayOffConfigId\" JOIN " + People.Replace("\"EmployeeEntities\" e", "\"EmployeeEntities\" e ON e.\"Id\" = t.\"EmployeeId\""), "NOT t.\"IsDeleted\" AND NOT e.\"IsDeleted\"",
            [
                new("fromDate", "Từ ngày", "date", "t.\"FromDate\""), new("toDate", "Đến ngày", "date", "t.\"ToDate\""), .. PeopleFields,
                new("leaveType", "Loại nghỉ", "text", "c.\"Name\""), new("days", "Số ngày", "number", "t.\"TotalDays\""),
                new("status", "Trạng thái", "enum", "t.\"Status\"", [new("PENDING", "Chờ duyệt"), new("APPROVED", "Đã duyệt"), new("REJECTED", "Từ chối"), new("CANCELLED", "Đã hủy")]),
            ]),
        new("payroll", "Bảng lương", "Mỗi dòng là lương một tháng của một nhân viên, không gồm phiếu đã hủy", PermissionCodes.PayrollSalaryView,
            "\"SalaryEntities\" t JOIN " + People.Replace("\"EmployeeEntities\" e", "\"EmployeeEntities\" e ON e.\"Id\" = t.\"EmployeeId\""), $"NOT t.\"IsDeleted\" AND NOT e.\"IsDeleted\" AND t.\"Status\" <> '{SalaryStatus.Cancelled}'",
            [
                new("month", "Kỳ lương", "date", "make_date(t.\"Year\", t.\"Month\", 1)"), .. PeopleFields,
                new("status", "Trạng thái", "enum", "t.\"Status\"", [new(SalaryStatus.Draft, "Nháp"), new(SalaryStatus.Processing, "Đang tính"), new(SalaryStatus.Approved, "Đã chốt"), new(SalaryStatus.Paid, "Đã trả")]),
                new("gross", "Tổng thu nhập", "money", "t.\"GrossSalary\""), new("deduction", "Khấu trừ", "money", "t.\"TotalDeduction\""), new("net", "Thực nhận", "money", "t.\"NetSalary\""),
            ]),
        new("candidates", "Ứng viên", "Mỗi dòng là một hồ sơ ứng tuyển", PermissionCodes.RecruitmentCandidateView,
            "\"CandidateEntities\" t LEFT JOIN \"HiringPlanEntities\" h ON h.\"Id\" = t.\"HiringPlanId\" LEFT JOIN \"HiringSourceEntities\" s ON s.\"Id\" = t.\"HiringSourceId\"", "NOT t.\"IsDeleted\"",
            [
                new("appliedAt", "Ngày ứng tuyển", "datetime", "t.\"AppliedAt\""), new("code", "Mã hồ sơ", "text", "t.\"Code\""), new("fullName", "Họ tên", "text", "t.\"FullName\""),
                new("planName", "Kế hoạch tuyển", "text", "h.\"Name\""), new("sourceName", "Nguồn", "text", "s.\"Name\""),
                new("status", "Trạng thái", "enum", "t.\"Status\"",
                [
                    new(CandidateStatus.New, "Mới"), new(CandidateStatus.Screening, "Sàng lọc"), new(CandidateStatus.Interview, "Phỏng vấn"), new(CandidateStatus.Waitlist, "Chờ thêm"),
                    new(CandidateStatus.Offer, "Đề nghị nhận việc"), new(CandidateStatus.Hired, "Đã nhận"), new(CandidateStatus.Rejected, "Từ chối"), new(CandidateStatus.Withdrawn, "Tự rút"),
                ]),
            ], PerEmployee: false),
    ];

    public DatasetList Get() => new([.. All.Where(d => currentUser.HasPermission(d.Permission))
        .Select(d => new DatasetDto(d.Code, d.Name, d.Description, [.. d.Fields.Select(f => f.ToDto())]))]);

    public async Task<DatasetResult> QueryAsync(string code, DatasetQuery query, CancellationToken ct)
    {
        var dataset = All.SingleOrDefault(d => d.Code == code && currentUser.HasPermission(d.Permission)) ?? throw AppException.NotFound("Không có bộ dữ liệu này.");
        var fields = dataset.Fields.ToDictionary(f => f.Code);
        Field Find(string? field) => field is not null && fields.TryGetValue(field, out var found) ? found : throw AppException.BadRequest($"Bộ dữ liệu không có trường {field}.");
        if (query.Limit is < 1 or > MaxLimit || query.Offset < 0)
        {
            throw AppException.BadRequest($"Mỗi lần lấy từ 1 đến {MaxLimit} dòng.");
        }

        var parameters = new Dictionary<string, object>();
        string Add(object value)
        {
            var name = $"p{parameters.Count}";
            parameters[name] = value;
            return $"@{name}";
        }

        var where = new List<string> { $"({dataset.Where})" };
        if (dataset.PerEmployee && await dataScope.GetEffectiveScopeAsync(dataset.Permission, ct) != DataScopes.All)
        {
            var visible = await context.EmployeeEntities.AsNoTracking().ApplyOwnerDataScopeAsync(x => x.Id, context, dataScope, dataset.Permission, ct);
            where.Add($"e.\"Id\" = ANY({Add(await visible.Select(x => x.Id).ToArrayAsync(ct))})");
        }

        where.AddRange((query.Filters ?? []).Select(f => Condition(Find(f.Field), f, Add)));
        var columns = new List<(DatasetColumn Column, string Sql)>();
        var groups = new List<string>();
        if (query.Aggregates is { Count: > 0 } aggregates)
        {
            foreach (var group in query.GroupBy ?? [])
            {
                var field = Find(group.Field);
                var expression = Bucket(field, group.Interval);
                columns.Add((new DatasetColumn(field.Code, field.Name, group.Interval is null ? field.Type : "date"), expression));
                groups.Add(expression);
            }

            foreach (var aggregate in aggregates)
            {
                columns.Add(Aggregate(aggregate, Find));
            }
        }
        else
        {
            columns.AddRange((query.Select is { Count: > 0 } select ? select.Distinct().Select(Find) : fields.Values).Select(f => (new DatasetColumn(f.Code, f.Name, f.Type), f.Sql)));
        }

        if (columns.Select(c => c.Column.Code).Distinct().Count() != columns.Count)
        {
            throw AppException.BadRequest("Có hai cột trùng tên.");
        }

        var body = new StringBuilder($" FROM {dataset.From} WHERE {string.Join(" AND ", where)}");
        if (groups.Count > 0)
        {
            body.Append($" GROUP BY {string.Join(", ", groups)}");
        }

        // Tên cột nằm trong dấu nháy, và đã qua danh sách khai sẵn hoặc khuôn chữ và số
        var order = (query.Sort ?? []).Select(s => columns.Any(c => c.Column.Code == s.Field)
            ? $"\"{s.Field}\" {(string.Equals(s.Dir, "DESC", StringComparison.OrdinalIgnoreCase) ? "DESC NULLS LAST" : "ASC NULLS LAST")}"
            : throw AppException.BadRequest($"Không sắp xếp được theo {s.Field}.")).ToList();
        if (order.Count == 0)
        {
            order.Add("1");
        }

        var list = string.Join(", ", columns.Select(c => $"{c.Sql} AS \"{c.Column.Code}\""));
        var inner = $"SELECT {list}{body}";
        var total = Convert.ToInt64((await sql.QueryAsync($"SELECT COUNT(*) AS n FROM ({inner}) q", parameters, ct))[0]["n"], CultureInfo.InvariantCulture);
        var rows = await sql.QueryAsync($"{inner} ORDER BY {string.Join(", ", order)} LIMIT {query.Limit} OFFSET {query.Offset}", parameters, ct);
        return new DatasetResult([.. columns.Select(c => c.Column)], rows, total);
    }

    private static string Bucket(Field field, string? interval)
    {
        if (interval is null)
        {
            return field.Sql;
        }

        var unit = interval switch
        {
            "DAY" => "day",
            "WEEK" => "week",
            "MONTH" => "month",
            "QUARTER" => "quarter",
            "YEAR" => "year",
            _ => null,
        };
        if (unit is null || !field.IsDate)
        {
            throw AppException.BadRequest($"Không nhóm được {field.Name} theo {interval}.");
        }

        return $"date_trunc('{unit}', {LocalDate(field)}::timestamp)::date";
    }

    private static string LocalDate(Field field) => field.Type == "datetime" ? $"({field.Sql} AT TIME ZONE '{TimeZone}')::date" : field.Sql;

    private static (DatasetColumn Column, string Sql) Aggregate(DatasetAggregate aggregate, Func<string?, Field> find)
    {
        var fn = aggregate.Fn ?? "";
        if (aggregate.Field is null && fn != "COUNT")
        {
            throw AppException.BadRequest("Phép tính này cần một trường.");
        }

        var field = aggregate.Field is null ? null : find(aggregate.Field);
        var name = aggregate.As ?? (field is null ? "count" : $"{field.Code}_{fn.ToLowerInvariant()}");
        if (!AliasRegex().IsMatch(name))
        {
            throw AppException.BadRequest("Tên cột kết quả chỉ gồm chữ không dấu, số và gạch dưới.");
        }

        if (fn is "SUM" or "AVG" && field is { IsNumber: false })
        {
            throw AppException.BadRequest($"Không tính tổng hoặc trung bình được cho {field.Name}.");
        }

        return fn switch
        {
            "COUNT" => (new DatasetColumn(name, "Số dòng", "number"), field is null ? "COUNT(*)" : $"COUNT({field.Sql})"),
            "COUNT_DISTINCT" => (new DatasetColumn(name, $"Số {field!.Name} khác nhau", "number"), $"COUNT(DISTINCT {field.Sql})"),
            "SUM" => (new DatasetColumn(name, $"Tổng {field!.Name}", field.Type), $"COALESCE(SUM({field.Sql}), 0)"),
            "AVG" => (new DatasetColumn(name, $"Trung bình {field!.Name}", field.Type), $"ROUND(AVG({field.Sql}), 6)"),
            "MIN" => (new DatasetColumn(name, $"{field!.Name} nhỏ nhất", field.Type), $"MIN({field.Sql})"),
            "MAX" => (new DatasetColumn(name, $"{field!.Name} lớn nhất", field.Type), $"MAX({field.Sql})"),
            _ => throw AppException.BadRequest($"Không có phép tính {fn}."),
        };
    }

    private static string Condition(Field field, DatasetFilter filter, Func<object, string> add)
    {
        // Lọc thời điểm theo ngày: so cả ngày, đúng với ý "từ ngày đến ngày"
        var byDate = field.Type == "datetime" && filter.Value.ValueKind != JsonValueKind.Null;
        var left = byDate ? LocalDate(field) : field.Sql;
        string Value(JsonElement value) => add(Parse(field, value));
        List<JsonElement> Values(int? count)
        {
            var list = filter.Value.ValueKind == JsonValueKind.Array ? filter.Value.EnumerateArray().ToList() : [];
            return list.Count > 0 && list.Count <= 1000 && (count is null || list.Count == count) ? list : throw AppException.BadRequest($"Giá trị lọc của {field.Name} không hợp lệ.");
        }

        switch (filter.Op)
        {
            case "EQ": return $"{left} = {Value(filter.Value)}";
            case "NE": return $"{left} IS DISTINCT FROM {Value(filter.Value)}";
            case "GT": return $"{left} > {Value(filter.Value)}";
            case "GTE": return $"{left} >= {Value(filter.Value)}";
            case "LT": return $"{left} < {Value(filter.Value)}";
            case "LTE": return $"{left} <= {Value(filter.Value)}";
            case "BETWEEN":
                var range = Values(2);
                return $"{left} BETWEEN {Value(range[0])} AND {Value(range[1])}";
            case "IN": return $"{left} IN ({string.Join(", ", Values(null).Select(Value))})";
            case "CONTAINS":
                if (field.Type != "text" || filter.Value.ValueKind != JsonValueKind.String)
                {
                    throw AppException.BadRequest($"Không lọc chứa chữ được trên {field.Name}.");
                }

                return $"{left} ILIKE {add(LikePattern(filter.Value.GetString()!))} ESCAPE '\\'";
            case "IS_NULL": return $"{field.Sql} IS NULL";
            case "NOT_NULL": return $"{field.Sql} IS NOT NULL";
            default: throw AppException.BadRequest($"Không có phép so sánh {filter.Op}.");
        }
    }

    private static string LikePattern(string text) => $"%{text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";

    private static object Parse(Field field, JsonElement value)
    {
        try
        {
            return field.Type switch
            {
                "number" or "money" => value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : decimal.Parse(value.GetString()!, CultureInfo.InvariantCulture),
                "date" => DateOnly.ParseExact(value.GetString()![..10], "yyyy-MM-dd", CultureInfo.InvariantCulture),
                "datetime" => value.GetString() is { Length: > 10 } text
                    ? DateOnly.FromDateTime(DateTimeOffset.Parse(text, CultureInfo.InvariantCulture).ToOffset(TimeSpan.FromHours(7)).DateTime)
                    : DateOnly.ParseExact(value.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                "bool" => value.GetBoolean(),
                _ => value.GetString() ?? throw new FormatException(),
            };
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException or OverflowException or NullReferenceException)
        {
            throw AppException.BadRequest($"Giá trị lọc của {field.Name} không hợp lệ.");
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,40}$")]
    private static partial Regex AliasRegex();
}
