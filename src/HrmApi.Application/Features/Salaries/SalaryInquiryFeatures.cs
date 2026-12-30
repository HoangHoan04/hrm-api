using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.Common.Models;
using HrmApi.Application.Common.Services;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace HrmApi.Application.Features.Salaries
{
    public class SalaryInquiryMessageDto
    {
        public Guid Id { get; set; }
        public string SenderName { get; set; } = string.Empty;
        public bool FromEmployee { get; set; }
        public string Content { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class SalaryInquiryDto
    {
        public Guid Id { get; set; }
        public Guid SalaryId { get; set; }
        public string PeriodCode { get; set; } = string.Empty;
        public Guid EmployeeId { get; set; }
        public string? EmployeeCode { get; set; }
        public string? EmployeeName { get; set; }
        public Guid? LineItemId { get; set; }
        public string? ItemName { get; set; }
        public decimal? ItemAmount { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime LastMessageAt { get; set; }
        public DateTime? ResolvedAt { get; set; }
        public List<SalaryInquiryMessageDto> Messages { get; set; } = [];
    }

    public class GetSalaryInquiriesPagedQuery : PagedRequest, IRequest<PagedResult<SalaryInquiryDto>>
    {
        public string? Status { get; set; }
        public Guid? CompanyId { get; set; }
        public Guid? EmployeeId { get; set; }
        public Guid? SalaryId { get; set; }
    }

    public class GetMySalaryInquiriesQuery : IRequest<List<SalaryInquiryDto>>
    {
        public Guid? SalaryId { get; set; }
    }

    public class CreateSalaryInquiryCommand : IRequest<SalaryInquiryDto>
    {
        public Guid SalaryId { get; set; }
        public Guid? LineItemId { get; set; }
        public string? Content { get; set; }
    }

    public abstract class SalaryInquiryRequest
    {
        public Guid Id { get; set; }

        /// <summary>Gọi từ ứng dụng của nhân viên: chỉ được chạm vào thắc mắc của chính mình.</summary>
        [JsonIgnore]
        public bool AsEmployee { get; set; }
    }

    public class GetSalaryInquiryQuery : SalaryInquiryRequest, IRequest<SalaryInquiryDto> { }

    public class ReplySalaryInquiryCommand : SalaryInquiryRequest, IRequest<SalaryInquiryDto>
    {
        public string? Content { get; set; }
    }

    public class ResolveSalaryInquiryCommand : SalaryInquiryRequest, IRequest<SalaryInquiryDto> { }

    public class SalaryInquiryHandlers(
        IApplicationDbContext context,
        ICurrentUserService currentUser,
        IDataScopeService dataScope,
        INotificationService notifications) :
        IRequestHandler<GetSalaryInquiriesPagedQuery, PagedResult<SalaryInquiryDto>>,
        IRequestHandler<GetMySalaryInquiriesQuery, List<SalaryInquiryDto>>,
        IRequestHandler<CreateSalaryInquiryCommand, SalaryInquiryDto>,
        IRequestHandler<GetSalaryInquiryQuery, SalaryInquiryDto>,
        IRequestHandler<ReplySalaryInquiryCommand, SalaryInquiryDto>,
        IRequestHandler<ResolveSalaryInquiryCommand, SalaryInquiryDto>
    {
        private const string TargetType = "SALARY_INQUIRY";
        private const int MaxLength = 2000;

        public async Task<PagedResult<SalaryInquiryDto>> Handle(GetSalaryInquiriesPagedQuery request, CancellationToken cancellationToken)
        {
            IQueryable<SalaryInquiryEntity> query = await context.SalaryInquiryEntities.AsNoTracking()
                .Where(x => !x.IsDeleted
                    && (request.CompanyId == null || x.CompanyId == request.CompanyId)
                    && (request.EmployeeId == null || x.EmployeeId == request.EmployeeId)
                    && (request.SalaryId == null || x.SalaryId == request.SalaryId))
                .ApplyOwnerDataScopeAsync(x => x.EmployeeId, context, dataScope, PermissionCodes.PayrollInquiryView, cancellationToken);
            if (!string.IsNullOrWhiteSpace(request.Status))
            {
                string status = request.Status.Trim().ToUpperInvariant();
                query = query.Where(x => x.Status == status);
            }

            int total = await query.CountAsync(cancellationToken);
            List<SalaryInquiryDto> items = await Project(query
                    .OrderBy(x => x.Status == SalaryInquiryStatus.Open ? 0 : 1)
                    .ThenByDescending(x => x.LastMessageAt)
                    .Skip((request.PageIndex - 1) * request.PageSize)
                    .Take(request.PageSize))
                .ToListAsync(cancellationToken);
            return new PagedResult<SalaryInquiryDto>(items, total, request.PageIndex, request.PageSize);
        }

        public async Task<List<SalaryInquiryDto>> Handle(GetMySalaryInquiriesQuery request, CancellationToken cancellationToken)
        {
            Guid employeeId = MyEmployeeId();
            return await Project(context.SalaryInquiryEntities.AsNoTracking()
                    .Where(x => !x.IsDeleted && x.EmployeeId == employeeId && (request.SalaryId == null || x.SalaryId == request.SalaryId))
                    .OrderByDescending(x => x.LastMessageAt))
                .ToListAsync(cancellationToken);
        }

        public async Task<SalaryInquiryDto> Handle(CreateSalaryInquiryCommand request, CancellationToken cancellationToken)
        {
            Guid employeeId = MyEmployeeId();
            string content = Clean(request.Content);
            SalaryEntity salary = await context.SalaryEntities.AsNoTracking()
                .Include(x => x.LineItems)
                .FirstOrDefaultAsync(x => x.Id == request.SalaryId && !x.IsDeleted && x.EmployeeId == employeeId
                    && (x.Status == SalaryStatus.Approved || x.Status == SalaryStatus.Paid), cancellationToken)
                ?? throw new BusinessException("Không tìm thấy phiếu lương.");
            SalaryLineItemEntity? line = null;
            if (request.LineItemId.HasValue)
            {
                line = salary.LineItems.FirstOrDefault(x => x.Id == request.LineItemId && !x.IsDeleted)
                    ?? throw new BusinessException("Dòng này không có trong phiếu lương.");
            }

            bool open = await context.SalaryInquiryEntities.AnyAsync(x => !x.IsDeleted && x.SalaryId == salary.Id
                && x.LineItemId == request.LineItemId && x.Status != SalaryInquiryStatus.Resolved, cancellationToken);
            if (open)
            {
                throw new BusinessException("Bạn đã có thắc mắc đang mở cho mục này. Vui lòng nhắn tiếp trong thắc mắc đó.");
            }

            SalaryInquiryEntity inquiry = new()
            {
                SalaryId = salary.Id,
                EmployeeId = employeeId,
                CompanyId = salary.CompanyId,
                LineItemId = line?.Id,
                ItemName = line?.ItemName,
                ItemAmount = line?.Amount,
                CreatedBy = currentUser.UserId ?? Guid.Empty,
            };
            _ = context.SalaryInquiryEntities.Add(inquiry);
            string name = await AddMessageAsync(inquiry, content, fromEmployee: true, cancellationToken);
            _ = await context.SaveChangesAsync(cancellationToken);

            _ = await notifications.NotifyAdminsAsync(
                "Thắc mắc phiếu lương",
                $"{name} hỏi về {line?.ItemName ?? "phiếu lương"} tháng {salary.Month:D2}/{salary.Year}.",
                NotificationType.System, NotificationSeverity.Warning, "/payroll/salary-inquiry", TargetType, inquiry.Id,
                salary.CompanyId, currentUser.UserId, cancellationToken);
            return await GetAsync(inquiry.Id, cancellationToken);
        }

        public async Task<SalaryInquiryDto> Handle(GetSalaryInquiryQuery request, CancellationToken cancellationToken)
        {
            return await GetAsync((await FindAsync(request, PermissionCodes.PayrollInquiryView, cancellationToken)).Id, cancellationToken);
        }

        public async Task<SalaryInquiryDto> Handle(ReplySalaryInquiryCommand request, CancellationToken cancellationToken)
        {
            string content = Clean(request.Content);
            SalaryInquiryEntity inquiry = await FindAsync(request, PermissionCodes.PayrollInquiryReply, cancellationToken);
            string name = await AddMessageAsync(inquiry, content, request.AsEmployee, cancellationToken);
            inquiry.Status = request.AsEmployee ? SalaryInquiryStatus.Open : SalaryInquiryStatus.Answered;
            inquiry.ResolvedAt = null;
            _ = await context.SaveChangesAsync(cancellationToken);
            if (request.AsEmployee)
            {
                _ = await notifications.NotifyAdminsAsync(
                    "Thắc mắc phiếu lương", $"{name} đã nhắn thêm về phiếu lương.", NotificationType.System, NotificationSeverity.Info,
                    "/payroll/salary-inquiry", TargetType, inquiry.Id, inquiry.CompanyId, currentUser.UserId, cancellationToken);
            }
            else
            {
                await NotifyEmployeeAsync(inquiry, "Phòng nhân sự đã trả lời thắc mắc phiếu lương của bạn.", cancellationToken);
            }

            return await GetAsync(inquiry.Id, cancellationToken);
        }

        public async Task<SalaryInquiryDto> Handle(ResolveSalaryInquiryCommand request, CancellationToken cancellationToken)
        {
            SalaryInquiryEntity inquiry = await FindAsync(request, PermissionCodes.PayrollInquiryReply, cancellationToken);
            if (inquiry.Status != SalaryInquiryStatus.Resolved)
            {
                inquiry.Status = SalaryInquiryStatus.Resolved;
                inquiry.ResolvedAt = DateTime.UtcNow;
                inquiry.UpdatedAt = DateTime.UtcNow;
                _ = await context.SaveChangesAsync(cancellationToken);
                if (!request.AsEmployee)
                {
                    await NotifyEmployeeAsync(inquiry, "Thắc mắc phiếu lương của bạn đã được đóng. Bạn nhắn thêm nếu vẫn chưa rõ.", cancellationToken);
                }
            }

            return await GetAsync(inquiry.Id, cancellationToken);
        }

        private async Task<SalaryInquiryEntity> FindAsync(SalaryInquiryRequest request, string permission, CancellationToken cancellationToken)
        {
            SalaryInquiryEntity? inquiry = await context.SalaryInquiryEntities
                .FirstOrDefaultAsync(x => x.Id == request.Id && !x.IsDeleted, cancellationToken);
            bool allowed = inquiry != null && (request.AsEmployee
                ? inquiry.EmployeeId == MyEmployeeId()
                : await context.CanViewEmployeeAsync(inquiry.EmployeeId, dataScope, permission, cancellationToken));
            return allowed ? inquiry! : throw new BusinessException("Không tìm thấy thắc mắc.");
        }

        private async Task<string> AddMessageAsync(SalaryInquiryEntity inquiry, string content, bool fromEmployee, CancellationToken cancellationToken)
        {
            string? name = await context.EmployeeEntities.AsNoTracking()
                .Where(x => x.Id == currentUser.EmployeeId)
                .Select(x => x.FullName ?? x.LastName + " " + x.FirstName)
                .FirstOrDefaultAsync(cancellationToken);
            name = string.IsNullOrWhiteSpace(name) ? currentUser.Username ?? "Nhân sự" : name.Trim();
            inquiry.LastMessageAt = DateTime.UtcNow;
            inquiry.UpdatedAt = DateTime.UtcNow;
            _ = context.SalaryInquiryMessageEntities.Add(new SalaryInquiryMessageEntity
            {
                InquiryId = inquiry.Id,
                SenderUserId = currentUser.UserId,
                SenderName = name,
                FromEmployee = fromEmployee,
                Content = content,
                CreatedBy = currentUser.UserId ?? Guid.Empty,
            });
            return name;
        }

        private Task NotifyEmployeeAsync(SalaryInquiryEntity inquiry, string content, CancellationToken cancellationToken)
        {
            return notifications.CreateNotifyForEmployeeAsync(
                inquiry.EmployeeId, "Thắc mắc phiếu lương", content, NotificationType.System, NotificationSeverity.Info,
                null, TargetType, inquiry.Id, currentUser.UserId, cancellationToken);
        }

        private Task<SalaryInquiryDto> GetAsync(Guid id, CancellationToken cancellationToken)
        {
            return Project(context.SalaryInquiryEntities.AsNoTracking().Where(x => x.Id == id)).FirstAsync(cancellationToken);
        }

        private Guid MyEmployeeId() => currentUser.EmployeeId ?? throw new BusinessException("Tài khoản chưa gắn nhân viên.");

        private static string Clean(string? content)
        {
            content = content?.Trim();
            return string.IsNullOrEmpty(content) ? throw new BusinessException("Vui lòng nhập nội dung.")
                : content.Length > MaxLength ? throw new BusinessException($"Nội dung tối đa {MaxLength} ký tự.")
                : content;
        }

        private static IQueryable<SalaryInquiryDto> Project(IQueryable<SalaryInquiryEntity> query)
        {
            return query.Select(x => new SalaryInquiryDto
            {
                Id = x.Id,
                SalaryId = x.SalaryId,
                PeriodCode = x.Salary!.PeriodCode,
                EmployeeId = x.EmployeeId,
                EmployeeCode = x.Employee!.Code,
                EmployeeName = x.Employee.FullName ?? x.Employee.LastName + " " + x.Employee.FirstName,
                LineItemId = x.LineItemId,
                ItemName = x.ItemName,
                ItemAmount = x.ItemAmount,
                Status = x.Status,
                CreatedAt = x.CreatedAt,
                LastMessageAt = x.LastMessageAt,
                ResolvedAt = x.ResolvedAt,
                Messages = x.Messages.Where(m => !m.IsDeleted).OrderBy(m => m.CreatedAt).Select(m => new SalaryInquiryMessageDto
                {
                    Id = m.Id,
                    SenderName = m.SenderName,
                    FromEmployee = m.FromEmployee,
                    Content = m.Content,
                    CreatedAt = m.CreatedAt,
                }).ToList(),
            });
        }
    }
}
