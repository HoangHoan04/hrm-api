using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Services;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Core;

public sealed record CoreTrend(DateOnly Date, decimal Value);

public sealed record CoreMetric(
    string Code, string Name, string Group, string Unit, decimal Value, decimal? Previous, string GoodWhen, string Url, IReadOnlyList<CoreTrend>? Trend = null);

public sealed record CoreMetricList(IReadOnlyList<CoreMetric> Metrics);

public sealed record CoreHit(string Type, string TypeName, string Id, string Title, string? Subtitle, string Url);

public sealed record CoreHitList(IReadOnlyList<CoreHit> Items);

/// <summary>Chỉ số cho trang chủ điều hành và kết quả cho ô tìm kiếm của Core, theo đúng quyền và phạm vi dữ liệu của người đang dùng.</summary>
public sealed class CoreModuleService(IApplicationDbContext db, ICurrentUserService currentUser, IDataScopeService dataScope)
{
    private const string Group = "Nhân sự";
    private static readonly string[] Left = [EmployeeWorkStatus.Resigned, EmployeeWorkStatus.Retired];

    private Task<IQueryable<EmployeeEntity>> VisibleAsync(string permission, CancellationToken ct) =>
        db.EmployeeEntities.AsNoTracking().Where(e => !e.IsDeleted).ApplyOwnerDataScopeAsync(e => e.Id, db, dataScope, permission, ct);

    public async Task<CoreMetricList> GetMetricsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        int length = to.DayNumber - from.DayNumber + 1;
        if (length is < 1 or > 1100)
        {
            throw AppException.BadRequest("Khoảng thời gian không hợp lệ.");
        }

        DateOnly previous = from.AddDays(-length);
        List<CoreMetric> metrics = [];
        if (currentUser.HasPermission(PermissionCodes.HrEmployeeView))
        {
            var people = await (await VisibleAsync(PermissionCodes.HrEmployeeView, ct)).Select(e => new { e.JoinDate, e.ResignationDate, e.Status }).ToListAsync(ct);
            var rows = people.Select(e => (
                Join: DateOnly.FromDateTime(e.JoinDate),
                // Đã nghỉ mà thiếu ngày nghỉ thì không tính vào quân số, và không biết thuộc kỳ nào
                Leave: e.ResignationDate.HasValue ? DateOnly.FromDateTime(e.ResignationDate.Value) : Left.Contains(e.Status) ? DateOnly.MinValue : (DateOnly?)null)).ToList();
            int Working(DateOnly day) => rows.Count(r => r.Join <= day && (r.Leave == null || r.Leave > day));
            int Joined(DateOnly first, DateOnly last) => rows.Count(r => r.Join >= first && r.Join <= last);
            int Gone(DateOnly first, DateOnly last) => rows.Count(r => r.Leave >= first && r.Leave <= last);
            DateOnly before = from.AddDays(-1);
            metrics.Add(new CoreMetric("headcount", "Nhân viên đang làm", Group, "COUNT", Working(to), Working(before), "UP", "/human-resource/employee"));
            metrics.Add(new CoreMetric("new_hires", "Nhân viên mới", Group, "COUNT", Joined(from, to), Joined(previous, before), "UP", "/human-resource/employee"));
            metrics.Add(new CoreMetric("leavers", "Nhân viên nghỉ việc", Group, "COUNT", Gone(from, to), Gone(previous, before), "DOWN", "/human-resource/employee"));
        }

        if (currentUser.HasPermission(PermissionCodes.PayrollSalaryView))
        {
            IQueryable<Guid> visible = (await VisibleAsync(PermissionCodes.PayrollSalaryView, ct)).Select(e => e.Id);
            int first = previous.Year * 12 + previous.Month;
            int last = to.Year * 12 + to.Month;
            var months = await db.SalaryEntities.AsNoTracking()
                .Where(s => !s.IsDeleted && visible.Contains(s.EmployeeId) && (s.Status == SalaryStatus.Approved || s.Status == SalaryStatus.Paid)
                    && s.Year * 12 + s.Month >= first && s.Year * 12 + s.Month <= last)
                .GroupBy(s => new { s.Year, s.Month }).Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(s => s.GrossSalary) }).ToListAsync(ct);
            // Lương tháng nào tính vào ngày cuối của tháng đó
            var costs = months.Select(m => new CoreTrend(new DateOnly(m.Year, m.Month, DateTime.DaysInMonth(m.Year, m.Month)), m.Total)).OrderBy(m => m.Date).ToList();
            List<CoreTrend> now = [.. costs.Where(m => m.Date >= from && m.Date <= to)];
            metrics.Add(new CoreMetric("payroll_cost", "Chi phí lương đã chốt", Group, "VND", now.Sum(m => m.Value),
                costs.Where(m => m.Date >= previous && m.Date < from).Sum(m => m.Value), "DOWN", "/payroll/run", now));
        }

        if (currentUser.HasPermission(PermissionCodes.OperateTimekeepingView))
        {
            IQueryable<Guid> visible = (await VisibleAsync(PermissionCodes.OperateTimekeepingView, ct)).Select(e => e.Id);
            DateOnly today = BusinessDateHelper.Today();
            int absent = await visible.CountAsync(id =>
                db.TimekeepingEntities.Any(t => !t.IsDeleted && t.EmployeeId == id && t.WorkDate == today && t.Status == AttendanceStatus.ABSENT)
                || db.RegisterDayOffEntities.Any(l => !l.IsDeleted && l.EmployeeId == id && l.Status == DayOffStatus.APPROVED && l.Session == LeaveSession.FULL && l.FromDate <= today && l.ToDate >= today), ct);
            metrics.Add(new CoreMetric("absent_today", "Vắng hôm nay", Group, "COUNT", absent, null, "DOWN", "/operate-manager/time-attendance/timekeeping"));
        }

        return new CoreMetricList(metrics);
    }

    public async Task<CoreHitList> SearchAsync(string? q, int limit, CancellationToken ct)
    {
        if (q?.Trim() is not { Length: >= 2 } text)
        {
            return new CoreHitList([]);
        }

        string term = text.ToLowerInvariant();
        limit = Math.Clamp(limit, 1, 20);
        List<CoreHit> hits = [];
        async Task AddAsync(string permission, string type, string typeName, string url, Func<Task<IQueryable<Hit>>> rows)
        {
            if (currentUser.HasPermission(permission) && hits.Count < limit)
            {
                hits.AddRange((await (await rows()).Take(limit - hits.Count).ToListAsync(ct)).Select(r => new CoreHit(type, typeName, r.Id.ToString(), r.Title, r.Note, url + r.Id)));
            }
        }

        await AddAsync(PermissionCodes.HrEmployeeView, "EMPLOYEE", "Nhân viên", "/human-resource/employee/detail/", async () =>
            (await VisibleAsync(PermissionCodes.HrEmployeeView, ct))
                .Where(e => e.Code.ToLower().Contains(term) || (e.FullName ?? e.LastName + " " + e.FirstName).ToLower().Contains(term)
                    || e.CompanyEmail!.ToLower().Contains(term) || e.Phone.ToLower().Contains(term))
                .OrderBy(e => e.Code).Select(e => new Hit { Id = e.Id, Title = e.FullName ?? e.LastName + " " + e.FirstName, Note = e.Department == null ? e.Code : e.Code + " · " + e.Department.Name }));
        await AddAsync(PermissionCodes.OrgDepartmentView, "DEPARTMENT", "Phòng ban", "/organization/department/detail/", async () =>
            (await db.DepartmentEntities.AsNoTracking().Where(d => !d.IsDeleted).ApplyDepartmentDataScopeAsync(dataScope, PermissionCodes.OrgDepartmentView, ct))
                .Where(d => d.Code.ToLower().Contains(term) || d.Name.ToLower().Contains(term))
                .OrderBy(d => d.Code).Select(d => new Hit { Id = d.Id, Title = d.Name, Note = d.Code }));
        await AddAsync(PermissionCodes.HrContractView, "CONTRACT", "Hợp đồng lao động", "/human-resource/contract/list/detail/", async () =>
            (await db.ContractEntities.AsNoTracking().Where(c => !c.IsDeleted).ApplyContractDataScopeAsync(dataScope, PermissionCodes.HrContractView, ct))
                .Where(c => c.Code.ToLower().Contains(term))
                .OrderByDescending(c => c.CreatedAt).Select(c => new Hit { Id = c.Id, Title = c.Code, Note = c.Employee!.FullName }));
        await AddAsync(PermissionCodes.RecruitmentCandidateView, "CANDIDATE", "Ứng viên", "/recruitment/candidate/detail/", () => Task.FromResult(
            db.CandidateEntities.AsNoTracking().Where(c => !c.IsDeleted && (c.Code.ToLower().Contains(term) || c.FullName.ToLower().Contains(term)
                    || c.Phone!.ToLower().Contains(term) || c.Email!.ToLower().Contains(term)))
                .OrderByDescending(c => c.AppliedAt).Select(c => new Hit { Id = c.Id, Title = c.FullName, Note = c.Code })));
        return new CoreHitList(hits);
    }

    private sealed class Hit
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? Note { get; set; }
    }
}
