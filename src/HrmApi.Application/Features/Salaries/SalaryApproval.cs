using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.DTOs.Notification;
using HrmApi.Domain.Entities.Payroll;
using HrmApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Salaries
{
    /// <summary>Việc phải làm mỗi khi phiếu lương được duyệt, dù duyệt lẻ hay chốt cả kỳ.</summary>
    internal static class SalaryApproval
    {
        /// <summary>
        /// Đánh dấu tạm ứng, khấu trừ, thu nhập thêm đã tính. Phiếu duyệt sau lúc tính lương chưa có trong bảng lương thì giữ nguyên
        /// để không bị mất. Chưa lưu.
        /// </summary>
        public static async Task ApplySlipsAsync(IApplicationDbContext context, IReadOnlyCollection<SalaryEntity> salaries, CancellationToken cancellationToken)
        {
            DateTime now = DateTime.UtcNow;
            foreach (IGrouping<(int Year, int Month), SalaryEntity> period in salaries.GroupBy(x => (x.Year, x.Month)))
            {
                (int year, int month) = period.Key;
                List<Guid> employeeIds = period.Select(x => x.EmployeeId).Distinct().ToList();
                List<AdvanceEntity> advances = await context.AdvanceEntities
                    .Where(x => !x.IsDeleted && employeeIds.Contains(x.EmployeeId)
                        && x.DeductYear == year && x.DeductMonth == month && x.Status == SlipStatus.Approved)
                    .ToListAsync(cancellationToken);
                List<DeductionSlipEntity> deductions = await context.DeductionSlipEntities
                    .Where(x => !x.IsDeleted && employeeIds.Contains(x.EmployeeId)
                        && x.ApplyYear == year && x.ApplyMonth == month && x.Status == SlipStatus.Approved)
                    .ToListAsync(cancellationToken);
                List<CashAdditionSlipEntity> additions = await context.CashAdditionSlipEntities
                    .Where(x => !x.IsDeleted && employeeIds.Contains(x.EmployeeId)
                        && x.ApplyYear == year && x.ApplyMonth == month && x.Status == SlipStatus.Approved)
                    .ToListAsync(cancellationToken);
                List<ExpenseClaimEntity> expenses = await context.ExpenseClaimEntities
                    .Where(x => !x.IsDeleted && employeeIds.Contains(x.EmployeeId)
                        && (x.Status == ExpenseClaimStatus.Approved || x.Status == ExpenseClaimStatus.Paid))
                    .ToListAsync(cancellationToken);
                foreach (SalaryEntity salary in period)
                {
                    foreach (SalaryLineItemEntity line in salary.LineItems.Where(x => !x.IsDeleted && x.ItemCode == SalaryItemCode.Expense))
                    {
                        // Khoản đã chi riêng hoặc đã nằm trong phiếu lương tháng khác thì không trả lần nữa
                        ExpenseClaimEntity? claim = expenses.FirstOrDefault(x => x.EmployeeId == salary.EmployeeId && ExpenseLineName(x) == line.ItemName);
                        if (claim is null || !claim.PayWithSalary || (claim.Status == ExpenseClaimStatus.Paid && (claim.PayYear, claim.PayMonth) != (year, month)))
                        {
                            throw new BusinessException($"Phiếu lương tháng {month:D2}/{year} có khoản \"{line.ItemName}\" đã được chi hoặc không còn hiệu lực. Vui lòng chạy lại lương trước khi duyệt.");
                        }

                        if (claim.Status == ExpenseClaimStatus.Approved)
                        {
                            (claim.Status, claim.PayYear, claim.PayMonth, claim.PaidAt, claim.UpdatedAt) = (ExpenseClaimStatus.Paid, year, month, now, now);
                        }
                    }

                    List<AdvanceEntity> ownAdvances = advances.Where(x => x.EmployeeId == salary.EmployeeId).ToList();
                    if (Covers(salary, SalaryItemCode.Advance, ownAdvances.Sum(x => x.Amount)))
                    {
                        ownAdvances.ForEach(x => (x.Status, x.UpdatedAt) = (SlipStatus.Applied, now));
                    }

                    List<DeductionSlipEntity> ownDeductions = deductions.Where(x => x.EmployeeId == salary.EmployeeId).ToList();
                    if (Covers(salary, SalaryItemCode.OtherDeduction, ownDeductions.Sum(x => x.Amount)))
                    {
                        ownDeductions.ForEach(x => (x.Status, x.UpdatedAt) = (SlipStatus.Applied, now));
                    }

                    List<CashAdditionSlipEntity> ownAdditions = additions.Where(x => x.EmployeeId == salary.EmployeeId).ToList();
                    if (Covers(salary, SalaryItemCode.Bonus, ownAdditions.Sum(x => x.Amount)))
                    {
                        ownAdditions.ForEach(x => (x.Status, x.UpdatedAt) = (SlipStatus.Applied, now));
                    }
                }
            }
        }

        public static string ExpenseLineName(ExpenseClaimEntity claim) => $"Thanh toán {claim.Code}";

        public static bool Covers(SalaryEntity salary, string itemCode, decimal amount)
        {
            return salary.LineItems.Where(x => !x.IsDeleted && x.ItemCode == itemCode).Sum(x => x.Amount) >= amount;
        }

        public static async Task NotifyAsync(
            IApplicationDbContext context,
            INotificationService notifications,
            IReadOnlyCollection<SalaryEntity> salaries,
            Guid? senderId,
            CancellationToken cancellationToken)
        {
            List<Guid> employeeIds = salaries.Select(x => x.EmployeeId).Distinct().ToList();
            Dictionary<Guid, Guid?> userIds = await context.EmployeeEntities.AsNoTracking()
                .Where(x => employeeIds.Contains(x.Id) && !x.IsDeleted)
                .ToDictionaryAsync(x => x.Id, x => x.UserId, cancellationToken);
            _ = await notifications.SendManyAsync(
                salaries.Where(x => userIds.ContainsKey(x.EmployeeId)).Select(x => new CreateNotificationDto
                {
                    UserId = userIds[x.EmployeeId] ?? x.EmployeeId,
                    EmployeeId = x.EmployeeId,
                    Title = $"Phiếu lương tháng {x.Month:D2}/{x.Year}",
                    Content = $"Phiếu lương tháng {x.Month:D2}/{x.Year} của bạn đã được duyệt. Mở ứng dụng để xem chi tiết.",
                    Type = NotificationType.Payslip,
                    Severity = NotificationSeverity.Info,
                    TargetType = "SALARY",
                    TargetId = x.Id,
                    SenderId = senderId,
                }),
                cancellationToken);
        }
    }
}
