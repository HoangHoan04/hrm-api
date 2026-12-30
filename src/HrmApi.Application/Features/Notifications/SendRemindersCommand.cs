using HrmApi.Application.Common.Helpers;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HrmApi.Application.Features.Notifications
{
    /// <summary>Lời chúc sinh nhật và nhắc nhân viên chưa chấm vào ca. Chạy lại nhiều lần trong ngày vẫn chỉ gửi một lần.</summary>
    public class SendRemindersCommand : IRequest<int>
    {
        /// <summary>Giờ Việt Nam. Để trống là hiện tại.</summary>
        public DateTime? Now { get; set; }
    }

    public class SendRemindersCommandHandler : IRequestHandler<SendRemindersCommand, int>
    {
        private const string BirthdayTarget = "BIRTHDAY";
        private const string PunchTarget = "CHECK_IN_REMINDER";
        private static readonly TimeSpan BirthdayFrom = new(8, 0, 0);

        /// <summary>Nhắc trong khoảng từ 5 đến 30 phút sau giờ vào ca.</summary>
        private static readonly TimeSpan RemindAfter = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan RemindUntil = TimeSpan.FromMinutes(30);

        private readonly IApplicationDbContext _context;
        private readonly INotificationService _notifications;
        private readonly IAttendanceRuleService _rules;

        public SendRemindersCommandHandler(IApplicationDbContext context, INotificationService notifications, IAttendanceRuleService rules)
        {
            _context = context;
            _notifications = notifications;
            _rules = rules;
        }

        public async Task<int> Handle(SendRemindersCommand request, CancellationToken cancellationToken)
        {
            DateTime now = request.Now ?? BusinessDateHelper.NowLocal;
            DateOnly today = DateOnly.FromDateTime(now);
            int sent = now.TimeOfDay >= BirthdayFrom ? await SendBirthdaysAsync(today, cancellationToken) : 0;
            return sent + await SendPunchRemindersAsync(today, now.TimeOfDay, cancellationToken);
        }

        private async Task<int> SendBirthdaysAsync(DateOnly today, CancellationToken cancellationToken)
        {
            // Sinh ngày 29/2 thì năm thường chúc vào 28/2
            bool leapDay = today is { Month: 2, Day: 28 } && !DateTime.IsLeapYear(today.Year);
            List<EmployeeEntity> employees = await _context.EmployeeEntities.AsNoTracking()
                .Where(x => !x.IsDeleted && x.ResignationDate == null && x.DayOfBirth.Month == today.Month
                    && (x.DayOfBirth.Day == today.Day || (leapDay && x.DayOfBirth.Day == 29)))
                .ToListAsync(cancellationToken);
            HashSet<Guid> done = await SentTodayAsync(employees.Select(x => x.Id).ToList(), BirthdayTarget, today, cancellationToken);
            foreach (EmployeeEntity employee in employees.Where(x => !done.Contains(x.Id)))
            {
                _ = await _notifications.CreateNotifyForEmployeeAsync(
                    employee.Id, "Chúc mừng sinh nhật!", $"Chúc {employee.FullName ?? employee.FirstName} một ngày sinh nhật thật vui.",
                    NotificationType.Announcement, NotificationSeverity.Success, targetType: BirthdayTarget, targetId: employee.Id,
                    cancellationToken: cancellationToken);
            }

            return employees.Count - done.Count;
        }

        private async Task<int> SendPunchRemindersAsync(DateOnly today, TimeSpan now, CancellationToken cancellationToken)
        {
            TimeSpan from = now - RemindUntil, to = now - RemindAfter;
            if (to < TimeSpan.Zero)
            {
                return 0;
            }

            // Lọc trước theo giờ vào ca để không phải tính ca của mọi nhân viên mỗi lần chạy
            List<Guid> byPattern = await (
                from p in _context.EmployeeWorkPatternEntities.AsNoTracking()
                join m in _context.ShiftMasterEntities.AsNoTracking() on p.ShiftMasterId equals m.Id
                where !p.IsDeleted && p.IsActive && p.EffectiveFrom <= today && (p.EffectiveTo == null || p.EffectiveTo >= today)
                    && !m.IsDeleted && m.StartTime >= @from && m.StartTime <= to
                select p.EmployeeId).ToListAsync(cancellationToken);
            List<Guid> bySchedule = await (
                from s in _context.WorkScheduledEmployeeEntities.AsNoTracking()
                join m in _context.ShiftMasterEntities.AsNoTracking() on s.ShiftMasterId equals (Guid?)m.Id
                where !s.IsDeleted && s.WorkDate == today && m.StartTime >= @from && m.StartTime <= to
                select s.EmployeeId).ToListAsync(cancellationToken);
            List<Guid> candidates = byPattern.Union(bySchedule).ToList();
            if (candidates.Count == 0)
            {
                return 0;
            }

            List<Guid> punched = await _context.TimekeepingEntities.AsNoTracking()
                .Where(x => candidates.Contains(x.EmployeeId) && x.WorkDate == today && !x.IsDeleted && x.CheckInAt != null)
                .Select(x => x.EmployeeId)
                .ToListAsync(cancellationToken);
            HashSet<Guid> done = await SentTodayAsync(candidates, PunchTarget, today, cancellationToken);
            List<Guid> remaining = candidates.Except(punched).Except(done).ToList();
            List<EmployeeEntity> employees = await _context.EmployeeEntities.AsNoTracking()
                .Where(x => remaining.Contains(x.Id) && !x.IsDeleted && x.UserId != null && x.ResignationDate == null)
                .ToListAsync(cancellationToken);

            Dictionary<Guid, bool> holidays = [];
            int sent = 0;
            foreach (EmployeeEntity employee in employees)
            {
                Guid companyId = employee.CompanyId ?? Guid.Empty;
                if (!holidays.TryGetValue(companyId, out bool isHoliday))
                {
                    HashSet<DateOnly> dates = await LeaveDayCalculator.LoadHolidayDatesAsync(
                        _context, today, today, employee.CompanyId, cancellationToken);
                    holidays[companyId] = isHoliday = dates.Count > 0;
                }

                if (isHoliday || await _rules.HasApprovedLeaveAsync(employee.Id, today, cancellationToken))
                {
                    continue;
                }

                WorkWindowResult window = await _rules.ResolveWorkWindowAsync(employee, today, cancellationToken);
                if (!window.IsScheduledWorkDay || window.StartTime < from || window.StartTime > to)
                {
                    continue;
                }

                _ = await _notifications.CreateNotifyForEmployeeAsync(
                    employee.Id, "Bạn chưa chấm vào ca", $"Ca của bạn bắt đầu lúc {window.StartTime:hh\\:mm}. Hãy chấm công nếu bạn đã đến nơi làm việc.",
                    NotificationType.Attendance, NotificationSeverity.Warning, targetType: PunchTarget, targetId: employee.Id,
                    cancellationToken: cancellationToken);
                sent++;
            }

            return sent;
        }

        private async Task<HashSet<Guid>> SentTodayAsync(List<Guid> employeeIds, string target, DateOnly today, CancellationToken cancellationToken)
        {
            DateTime start = BusinessDateHelper.ToUtc(today, TimeSpan.Zero);
            return (await _context.NotificationEntities.AsNoTracking()
                .Where(x => x.EmployeeId != null && employeeIds.Contains(x.EmployeeId.Value) && x.TargetType == target && x.CreatedAt >= start)
                .Select(x => x.EmployeeId!.Value)
                .ToListAsync(cancellationToken)).ToHashSet();
        }
    }
}
