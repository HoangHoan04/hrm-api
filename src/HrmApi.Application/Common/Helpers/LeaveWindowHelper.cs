using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Leave;
using HrmApi.Domain.Enums;

namespace HrmApi.Application.Common.Helpers
{
    /// <summary>
    /// Đơn nghỉ một phần ngày làm thay đổi giờ phải có mặt. Mọi mốc giờ tính từ đầu ngày công, từ 24 giờ trở lên là ngày hôm sau.
    /// </summary>
    public static class LeaveWindowHelper
    {
        /// <summary>Nhiều đơn cộng lại từ mức này trở lên coi như nghỉ cả ngày (chừa sai số làm tròn).</summary>
        public const decimal WholeDay = 0.999m;

        /// <summary>Giờ trong ca qua đêm nằm trước giờ vào ca thì thuộc ngày hôm sau.</summary>
        public static TimeSpan Offset(WorkWindowResult window, TimeSpan time)
        {
            return IsOvernight(window) && time < window.StartTime ? time.Add(TimeSpan.FromDays(1)) : time;
        }

        /// <summary>Khung nghỉ của đơn nửa ngày hoặc theo giờ.</summary>
        public static (TimeSpan From, TimeSpan To) Range(WorkWindowResult shift, LeaveSession session, TimeSpan? from, TimeSpan? to)
        {
            (TimeSpan start, TimeSpan end) = Shift(shift);
            TimeSpan middle = start + ((end - start) / 2);
            (TimeSpan From, TimeSpan To)? pause = Break(shift);
            return session switch
            {
                LeaveSession.AM => (start, pause?.To ?? middle),
                LeaveSession.PM => (pause?.From ?? middle, end),
                LeaveSession.HOURS when from.HasValue && to.HasValue => (Offset(shift, from.Value), Offset(shift, to.Value)),
                _ => (start, end),
            };
        }

        public static (decimal Hours, decimal Days) Measure(WorkWindowResult shift, TimeSpan from, TimeSpan to)
        {
            (TimeSpan start, TimeSpan end) = Shift(shift);
            (TimeSpan leaveFrom, TimeSpan leaveTo) = (Offset(shift, from), Offset(shift, to));
            if (leaveTo <= leaveFrom)
            {
                throw new BusinessException("Giờ kết thúc phải sau giờ bắt đầu.");
            }

            if (leaveFrom < start || leaveTo > end)
            {
                throw new BusinessException($"Giờ nghỉ phải nằm trong ca làm ({shift.StartTime:hh\\:mm} đến {shift.EndTime:hh\\:mm}).");
            }

            double shiftMinutes = Overlap(start, end, start, end) - PauseMinutes(shift, start, end);
            double leaveMinutes = Overlap(leaveFrom, leaveTo, start, end) - PauseMinutes(shift, leaveFrom, leaveTo);
            return leaveMinutes <= 0 || shiftMinutes <= 0
                ? throw new BusinessException("Khung giờ chọn chỉ có giờ nghỉ giữa ca.")
                : (Math.Round((decimal)leaveMinutes / 60m, 2), Math.Round((decimal)(leaveMinutes / shiftMinutes), 4));
        }

        /// <summary>Lùi giờ vào, đẩy sớm giờ ra hoặc ghi một khoảng vắng giữa ca theo đơn đã duyệt.</summary>
        public static void Apply(WorkWindowResult window, RegisterDayOffEntity leave)
        {
            (TimeSpan start, TimeSpan end) = Shift(window);
            (TimeSpan from, TimeSpan to) = Range(window, leave.Session, leave.FromTime, leave.ToTime);
            (TimeSpan From, TimeSpan To)? pause = Break(window);
            if (from <= start)
            {
                start = pause.HasValue && to >= pause.Value.From && to < pause.Value.To ? pause.Value.To : to;
            }
            else if (to >= end)
            {
                end = pause.HasValue && from > pause.Value.From && from <= pause.Value.To ? pause.Value.From : from;
            }
            else
            {
                window.LeaveBreaks.Add((from, to));
                return;
            }

            if (end < start)
            {
                end = start;
            }

            if (!pause.HasValue && leave.Session != LeaveSession.HOURS)
            {
                window.BreakMinutes = 0;
            }

            bool nextDay = end >= TimeSpan.FromDays(1);
            window.StartTime = start;
            window.EndTime = nextDay ? end.Subtract(TimeSpan.FromDays(1)) : end;
            window.IsOvernight = nextDay;
        }

        private static bool IsOvernight(WorkWindowResult window)
        {
            return window.IsOvernight || window.EndTime < window.StartTime;
        }

        private static (TimeSpan Start, TimeSpan End) Shift(WorkWindowResult window)
        {
            return (window.StartTime, IsOvernight(window) ? window.EndTime.Add(TimeSpan.FromDays(1)) : window.EndTime);
        }

        private static (TimeSpan From, TimeSpan To)? Break(WorkWindowResult window)
        {
            return window.BreakStartTime.HasValue && window.BreakEndTime.HasValue
                ? (Offset(window, window.BreakStartTime.Value), Offset(window, window.BreakEndTime.Value))
                : null;
        }

        private static double PauseMinutes(WorkWindowResult shift, TimeSpan from, TimeSpan to)
        {
            (TimeSpan From, TimeSpan To)? pause = Break(shift);
            (TimeSpan start, TimeSpan end) = Shift(shift);
            // Chỉ khai số phút nghỉ: trừ khi nghỉ trọn ca
            return pause.HasValue
                ? Overlap(from, to, pause.Value.From, pause.Value.To)
                : from <= start && to >= end ? shift.BreakMinutes : 0;
        }

        private static double Overlap(TimeSpan aFrom, TimeSpan aTo, TimeSpan bFrom, TimeSpan bTo)
        {
            TimeSpan from = aFrom > bFrom ? aFrom : bFrom;
            TimeSpan to = aTo < bTo ? aTo : bTo;
            return to > from ? (to - from).TotalMinutes : 0;
        }
    }
}
