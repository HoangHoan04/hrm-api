using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.Common.Services;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Expenses;

public sealed class ExpenseItemDto
{
    public string Category { get; set; } = ExpenseCategory.Other;
    public DateOnly SpentOn { get; set; }
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public string? InvoiceNumber { get; set; }
    public string? InvoiceUrl { get; set; }

    /// <summary>Cảnh báo cho người duyệt: vượt định mức, thiếu hóa đơn, trùng hóa đơn.</summary>
    public List<string> Warnings { get; set; } = [];
}

public sealed class SaveExpenseRequest
{
    public Guid? Id { get; set; }
    public string? Title { get; set; }
    public bool IsTrip { get; set; }
    public string? Destination { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public List<ExpenseItemDto> Items { get; set; } = [];
    public bool Submit { get; set; }
}

public sealed class ExpensePageQuery : PagedRequest
{
    public string? Status { get; set; }
    public Guid? EmployeeId { get; set; }
}

public record ExpenseClaimDto(
    Guid Id, string Code, Guid EmployeeId, string EmployeeCode, string? EmployeeName, string? DepartmentName, string Title, bool IsTrip, string? Destination, DateOnly FromDate, DateOnly ToDate,
    decimal TotalAmount, decimal? ApprovedAmount, string Status, bool PayWithSalary, int? PayYear, int? PayMonth, DateTime? PaidAt, string? ReviewNote, DateTime? CreatedAt);

public sealed record ExpenseDetailDto(ExpenseClaimDto Claim, IReadOnlyList<ExpenseItemDto> Items);

public sealed class ExpenseLimitDto
{
    public Guid? Id { get; set; }
    public string Category { get; set; } = string.Empty;
    public Guid? PositionMasterId { get; set; }
    public string? PositionName { get; set; }
    public decimal MaxPerDay { get; set; }
}

public class ReviewExpenseCommand : IRequest<bool>
{
    public Guid Id { get; set; }
    public bool Approve { get; set; }

    /// <summary>Số tiền duyệt; trống là duyệt đủ.</summary>
    public decimal? ApprovedAmount { get; set; }
    public string? Note { get; set; }
}

public class ReviewExpenseCommandHandler(ExpenseService service) : IRequestHandler<ReviewExpenseCommand, bool>
{
    public Task<bool> Handle(ReviewExpenseCommand request, CancellationToken cancellationToken) => service.ReviewAsync(request, cancellationToken);
}

/// <summary>Công tác phí và đề nghị thanh toán: nhân viên gửi kèm hóa đơn, quản lý duyệt, tiền trả cùng kỳ lương hoặc chi riêng.</summary>
public sealed class ExpenseService(IApplicationDbContext db, ICurrentUserService currentUser, IDataScopeService dataScope, IWorkflowEngine workflow, INotificationService notifications)
{
    private const string Url = "/payroll/expense", Target = "EXPENSE";

    public async Task<PagedResult<ExpenseClaimDto>> PageAsync(ExpensePageQuery request, CancellationToken ct)
        => await PageAsync(await db.ExpenseClaimEntities.AsNoTracking().Where(x => x.Status != ExpenseClaimStatus.Draft).ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.PayrollExpenseView, ct), request, ct);

    public async Task<PagedResult<ExpenseClaimDto>> MineAsync(ExpensePageQuery request, CancellationToken ct)
    {
        Guid me = Me();
        return await PageAsync(db.ExpenseClaimEntities.AsNoTracking().Where(x => x.EmployeeId == me), request, ct);
    }

    public async Task<ExpenseDetailDto> DetailAsync(Guid id, CancellationToken ct)
    {
        ExpenseClaimDto claim = await Map(db.ExpenseClaimEntities.AsNoTracking().Where(x => x.Id == id && !x.IsDeleted)).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Không tìm thấy đề nghị thanh toán.");
        if (claim.EmployeeId != currentUser.EmployeeId && !await CanSeeAsync(claim, ct))
        {
            throw AppException.Forbidden("Bạn không xem được đề nghị này.");
        }

        List<ExpenseItemEntity> items = await db.ExpenseItemEntities.AsNoTracking().Where(x => x.ClaimId == id && !x.IsDeleted).OrderBy(x => x.Order).ToListAsync(ct);
        Guid? position = await db.EmployeeEntities.Where(x => x.Id == claim.EmployeeId).Select(x => x.Position!.PositionMasterId).FirstOrDefaultAsync(ct);
        List<ExpenseLimitEntity> limits = await db.ExpenseLimitEntities.AsNoTracking().Where(x => !x.IsDeleted && (x.PositionMasterId == null || x.PositionMasterId == position)).ToListAsync(ct);
        List<string> numbers = [.. items.Where(x => x.InvoiceNumber != null).Select(x => x.InvoiceNumber!)];
        var used = await db.ExpenseItemEntities.AsNoTracking().Where(x => !x.IsDeleted && x.ClaimId != id && x.InvoiceNumber != null && numbers.Contains(x.InvoiceNumber)
                && x.Claim!.Status != ExpenseClaimStatus.Rejected && x.Claim.Status != ExpenseClaimStatus.Cancelled && x.Claim.Status != ExpenseClaimStatus.Draft && !x.Claim.IsDeleted)
            .Select(x => new { x.InvoiceNumber, x.Amount, x.Claim!.Code }).ToListAsync(ct);
        return new ExpenseDetailDto(claim, [.. items.Select(x =>
        {
            ExpenseItemDto dto = new() { Category = x.Category, SpentOn = x.SpentOn, Description = x.Description, Amount = x.Amount, InvoiceNumber = x.InvoiceNumber, InvoiceUrl = x.InvoiceUrl };
            decimal? limit = (limits.FirstOrDefault(l => l.Category == x.Category && l.PositionMasterId != null) ?? limits.FirstOrDefault(l => l.Category == x.Category))?.MaxPerDay;
            decimal sameDay = items.Where(i => i.Category == x.Category && i.SpentOn == x.SpentOn).Sum(i => i.Amount);
            if (limit is { } max && sameDay > max)
            {
                dto.Warnings.Add($"Vượt định mức {Money(max)} một ngày, đang là {Money(sameDay)}.");
            }

            if (x.InvoiceUrl is null && x.Category != ExpenseCategory.PerDiem)
            {
                dto.Warnings.Add("Chưa có ảnh hóa đơn.");
            }

            if (used.FirstOrDefault(u => u.InvoiceNumber == x.InvoiceNumber && u.Amount == x.Amount) is { } same)
            {
                dto.Warnings.Add($"Hóa đơn số {x.InvoiceNumber} cùng số tiền đã có trong {same.Code}.");
            }

            return dto;
        })]);
    }

    public async Task<Guid> SaveAsync(SaveExpenseRequest request, CancellationToken ct)
    {
        Guid me = Me();
        if (string.IsNullOrWhiteSpace(request.Title) || request.FromDate == default || request.ToDate < request.FromDate)
        {
            throw new BusinessException("Vui lòng nhập nội dung và khoảng ngày đúng.");
        }

        if (request.IsTrip && string.IsNullOrWhiteSpace(request.Destination))
        {
            throw new BusinessException("Vui lòng nhập nơi công tác.");
        }

        if (request.Items.Count is 0 or > 100)
        {
            throw new BusinessException("Vui lòng nhập từ 1 đến 100 khoản chi.");
        }

        DateOnly today = BusinessDateHelper.Today();
        for (int i = 0; i < request.Items.Count; i++)
        {
            ExpenseItemDto item = request.Items[i];
            string? error = !ExpenseCategory.Names.ContainsKey(item.Category) ? "loại chi không đúng" : item.Amount is <= 0 or > 10_000_000_000m ? "số tiền phải lớn hơn 0"
                : item.SpentOn < request.FromDate || item.SpentOn > request.ToDate ? "ngày chi phải nằm trong khoảng ngày của đề nghị" : item.SpentOn > today ? "ngày chi chưa tới" : null;
            if (error is not null)
            {
                throw new BusinessException($"Khoản {i + 1}: {error}.");
            }
        }

        ExpenseClaimEntity entity;
        if (request.Id is { } id)
        {
            entity = await db.ExpenseClaimEntities.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id && x.EmployeeId == me && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy đề nghị thanh toán.");
            if (entity.Status is not (ExpenseClaimStatus.Draft or ExpenseClaimStatus.Rejected))
            {
                throw new BusinessException("Chỉ sửa được bản nháp hoặc đề nghị bị từ chối.");
            }

            db.ExpenseItemEntities.RemoveRange(entity.Items);
            (entity.UpdatedAt, entity.UpdatedBy) = (DateTime.UtcNow, currentUser.UserId);
        }
        else
        {
            entity = new ExpenseClaimEntity { EmployeeId = me, Code = $"TT-{today:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", CreatedBy = currentUser.UserId ?? Guid.Empty };
            db.ExpenseClaimEntities.Add(entity);
        }

        (entity.Title, entity.IsTrip, entity.Destination, entity.FromDate, entity.ToDate) = (request.Title.Trim(), request.IsTrip, request.IsTrip ? request.Destination!.Trim() : null, request.FromDate, request.ToDate);
        entity.TotalAmount = request.Items.Sum(x => x.Amount);
        (entity.Status, entity.ReviewNote, entity.ReviewedAt, entity.ApproverId) = (request.Submit ? ExpenseClaimStatus.Submitted : ExpenseClaimStatus.Draft, null, null, null);
        for (int i = 0; i < request.Items.Count; i++)
        {
            ExpenseItemDto item = request.Items[i];
            db.ExpenseItemEntities.Add(new ExpenseItemEntity
            {
                ClaimId = entity.Id,
                Category = item.Category,
                SpentOn = item.SpentOn,
                Description = Clean(item.Description),
                Amount = item.Amount,
                InvoiceNumber = Clean(item.InvoiceNumber),
                InvoiceUrl = Clean(item.InvoiceUrl),
                Order = i,
                CreatedBy = currentUser.UserId ?? Guid.Empty,
            });
        }

        await db.SaveChangesAsync(ct);
        if (request.Submit)
        {
            EmployeeEntity owner = await db.EmployeeEntities.AsNoTracking().FirstAsync(x => x.Id == me, ct);
            await workflow.StartAsync(WorkflowEntityType.Expense, entity.Id, owner.CompanyId, ct);
            await notifications.NotifyAdminsAndApproverAsync(owner.DirectManagerId, "Đề nghị thanh toán chờ duyệt", $"{owner.FullName ?? owner.Code} đề nghị thanh toán {Money(entity.TotalAmount)}: {entity.Title}.",
                NotificationType.Payslip, NotificationSeverity.Info, Url, Target, entity.Id, owner.CompanyId, currentUser.UserId, ct);
        }

        return entity.Id;
    }

    public async Task CancelAsync(Guid id, CancellationToken ct)
    {
        Guid me = Me();
        ExpenseClaimEntity entity = await db.ExpenseClaimEntities.FirstOrDefaultAsync(x => x.Id == id && x.EmployeeId == me && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy đề nghị thanh toán.");
        if (entity.Status is not (ExpenseClaimStatus.Draft or ExpenseClaimStatus.Submitted or ExpenseClaimStatus.Rejected))
        {
            throw new BusinessException("Đề nghị đã duyệt nên không hủy được.");
        }

        (entity.Status, entity.UpdatedAt) = (ExpenseClaimStatus.Cancelled, DateTime.UtcNow);
        await workflow.CancelAsync(WorkflowEntityType.Expense, id, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> ReviewAsync(ReviewExpenseCommand request, CancellationToken ct)
    {
        ExpenseClaimEntity entity = await db.ExpenseClaimEntities.FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, ct) ?? throw AppException.NotFound("Không tìm thấy đề nghị thanh toán.");
        if (entity.Status != ExpenseClaimStatus.Submitted)
        {
            throw new BusinessException("Chỉ duyệt được đề nghị đang chờ duyệt.");
        }

        if (!request.Approve && string.IsNullOrWhiteSpace(request.Note))
        {
            throw new BusinessException("Vui lòng nhập lý do từ chối.");
        }

        if (request.ApprovedAmount is { } amount && (amount <= 0 || amount > entity.TotalAmount))
        {
            throw new BusinessException("Số tiền duyệt phải lớn hơn 0 và không quá số đề nghị.");
        }

        bool final = await workflow.DecideAsync(WorkflowEntityType.Expense, entity.Id, request.Approve, request.Note, ct);

        // Người duyệt bước trước giảm số tiền thì bước sau vẫn thấy số đã giảm
        entity.ApprovedAmount = request.Approve ? request.ApprovedAmount ?? entity.ApprovedAmount ?? entity.TotalAmount : null;
        if (request.Approve && !final)
        {
            await db.SaveChangesAsync(ct);
            return true;
        }

        (entity.Status, entity.ApproverId, entity.ReviewedAt) = (request.Approve ? ExpenseClaimStatus.Approved : ExpenseClaimStatus.Rejected, currentUser.EmployeeId, DateTime.UtcNow);
        (entity.ReviewNote, entity.UpdatedAt, entity.UpdatedBy) = (Clean(request.Note), DateTime.UtcNow, currentUser.UserId);
        if (request.Approve)
        {
            DateOnly month = await OpenMonthAsync(entity.EmployeeId, ct);
            (entity.PayYear, entity.PayMonth) = (month.Year, month.Month);
        }

        await db.SaveChangesAsync(ct);
        await NotifyAsync(entity, request.Approve ? "Đề nghị thanh toán đã được duyệt" : "Đề nghị thanh toán bị từ chối",
            request.Approve ? $"{entity.Title}: duyệt {Money(entity.ApprovedAmount!.Value)}, trả cùng lương tháng {entity.PayMonth:D2}/{entity.PayYear}." : $"{entity.Title}. Lý do: {request.Note}",
            request.Approve ? NotificationSeverity.Success : NotificationSeverity.Danger, ct);
        return true;
    }

    /// <summary>Đã chi riêng bằng tiền mặt hoặc chuyển khoản. Phiếu lương nháp còn khoản này sẽ phải chạy lại mới duyệt được.</summary>
    public async Task PayAsync(Guid id, CancellationToken ct)
    {
        ExpenseClaimEntity entity = await (await db.ExpenseClaimEntities.Where(x => x.Id == id && !x.IsDeleted)
            .ApplyOwnerDataScopeAsync(x => x.EmployeeId, db, dataScope, PermissionCodes.PayrollExpenseManage, ct)).FirstOrDefaultAsync(ct) ?? throw AppException.NotFound("Không tìm thấy đề nghị thanh toán.");
        if (entity.Status != ExpenseClaimStatus.Approved)
        {
            throw new BusinessException("Chỉ chi được đề nghị đã duyệt và chưa chi.");
        }

        (entity.Status, entity.PayWithSalary, entity.PaidAt, entity.UpdatedAt, entity.UpdatedBy) = (ExpenseClaimStatus.Paid, false, DateTime.UtcNow, DateTime.UtcNow, currentUser.UserId);
        (entity.PayYear, entity.PayMonth) = (null, null);
        await db.SaveChangesAsync(ct);
        await NotifyAsync(entity, "Đã chi đề nghị thanh toán", $"{entity.Title}: đã chi {Money(entity.ApprovedAmount ?? entity.TotalAmount)}.", NotificationSeverity.Success, ct);
    }

    public async Task<List<ExpenseLimitDto>> LimitsAsync(CancellationToken ct)
        => await db.ExpenseLimitEntities.AsNoTracking().Where(x => !x.IsDeleted).OrderBy(x => x.Category).ThenBy(x => x.PositionMaster!.Name)
            .Select(x => new ExpenseLimitDto { Id = x.Id, Category = x.Category, PositionMasterId = x.PositionMasterId, PositionName = x.PositionMaster!.Name, MaxPerDay = x.MaxPerDay }).ToListAsync(ct);

    /// <summary>Định mức bằng 0 là bỏ.</summary>
    public async Task SaveLimitAsync(ExpenseLimitDto request, CancellationToken ct)
    {
        if (!ExpenseCategory.Names.ContainsKey(request.Category) || request.MaxPerDay < 0)
        {
            throw new BusinessException("Vui lòng chọn loại chi và nhập định mức không âm.");
        }

        db.ExpenseLimitEntities.RemoveRange(await db.ExpenseLimitEntities.Where(x => x.Id == request.Id || (x.Category == request.Category && x.PositionMasterId == request.PositionMasterId)).ToListAsync(ct));
        if (request.MaxPerDay > 0)
        {
            db.ExpenseLimitEntities.Add(new ExpenseLimitEntity { Category = request.Category, PositionMasterId = request.PositionMasterId, MaxPerDay = request.MaxPerDay, CreatedBy = currentUser.UserId ?? Guid.Empty });
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task<PagedResult<ExpenseClaimDto>> PageAsync(IQueryable<ExpenseClaimEntity> query, ExpensePageQuery request, CancellationToken ct)
    {
        string search = request.Search?.Trim().ToLower() ?? string.Empty;
        query = query.Where(x => !x.IsDeleted && (request.Status == null || request.Status == "" || x.Status == request.Status) && (request.EmployeeId == null || x.EmployeeId == request.EmployeeId)
            && (search == "" || x.Code.ToLower().Contains(search) || x.Title.ToLower().Contains(search)));
        int total = await query.CountAsync(ct);
        List<ExpenseClaimDto> rows = await Map(query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((request.PageIndex - 1) * request.PageSize).Take(request.PageSize)).ToListAsync(ct);
        return new PagedResult<ExpenseClaimDto>(rows, total, request.PageIndex, request.PageSize);
    }

    /// <summary>Người xem được theo phạm vi, hoặc người đang giữ bước duyệt.</summary>
    private async Task<bool> CanSeeAsync(ExpenseClaimDto claim, CancellationToken ct)
        => (currentUser.HasPermission(PermissionCodes.PayrollExpenseView) && await db.CanViewEmployeeAsync(claim.EmployeeId, dataScope, PermissionCodes.PayrollExpenseView, ct))
            || (currentUser.EmployeeId is { } me && (await workflow.GetInboxAsync(me, ct)).Any(x => x.EntityId == claim.Id));

    /// <summary>Tháng này, hoặc tháng gần nhất mà phiếu lương của người đó chưa duyệt.</summary>
    private async Task<DateOnly> OpenMonthAsync(Guid employeeId, CancellationToken ct)
    {
        DateOnly today = BusinessDateHelper.Today(), month = new(today.Year, today.Month, 1);
        while (await db.SalaryEntities.AnyAsync(x => !x.IsDeleted && x.EmployeeId == employeeId && x.Year == month.Year && x.Month == month.Month
            && x.Status != SalaryStatus.Draft && x.Status != SalaryStatus.Processing && x.Status != SalaryStatus.Cancelled, ct))
        {
            month = month.AddMonths(1);
        }

        return month;
    }

    private static IQueryable<ExpenseClaimDto> Map(IQueryable<ExpenseClaimEntity> query) => query.Select(x => new ExpenseClaimDto(
        x.Id, x.Code, x.EmployeeId, x.Employee!.Code, x.Employee.FullName, x.Employee.Department!.Name, x.Title, x.IsTrip, x.Destination, x.FromDate, x.ToDate,
        x.TotalAmount, x.ApprovedAmount, x.Status, x.PayWithSalary, x.PayYear, x.PayMonth, x.PaidAt, x.ReviewNote, x.CreatedAt));

    private Task NotifyAsync(ExpenseClaimEntity entity, string title, string content, string severity, CancellationToken ct)
        => notifications.CreateNotifyForEmployeeAsync(entity.EmployeeId, title, content, NotificationType.Payslip, severity, Url, Target, entity.Id, currentUser.UserId, ct);

    private static string Money(decimal value) => $"{value.ToString("#,0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))} đ";

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private Guid Me() => currentUser.EmployeeId is { } id && id != Guid.Empty ? id : throw new BusinessException("Tài khoản chưa gắn với hồ sơ nhân viên.");
}
