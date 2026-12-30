namespace HrmApi.Application.Common.Helpers
{
    public static class BusinessDateHelper
    {
        private static readonly Lazy<TimeZoneInfo> VietnamTimeZone = new(ResolveVietnamTimeZone);

        public static TimeZoneInfo TimeZone => VietnamTimeZone.Value;

        public static DateTime NowLocal => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZone);

        public static DateOnly Today()
        {
            return DateOnly.FromDateTime(NowLocal);
        }

        /// <summary>Hôm nay theo giờ Việt Nam, dạng DateTime để so với các cột ngày lưu 00:00 UTC.</summary>
        public static DateTime TodayUtc()
        {
            return Today().ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        }

        /// <param name="workDate">Ngày công theo giờ Việt Nam.</param>
        /// <param name="timeOfDay">Từ 24 giờ trở lên là sang ngày hôm sau.</param>
        public static DateTime ToUtc(DateOnly workDate, TimeSpan timeOfDay)
        {
            DateTime local = workDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified).Add(timeOfDay);
            return TimeZoneInfo.ConvertTimeToUtc(local, TimeZone);
        }

        private static TimeZoneInfo ResolveVietnamTimeZone()
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
            }
            catch (InvalidTimeZoneException)
            {
                return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
            }
        }
    }
}
