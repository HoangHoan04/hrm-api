namespace HrmApi.Domain.Enums
{
    public static class ReportScheduleType
    {
        public const string ContractExpiry = "CONTRACT_EXPIRY";
        public const string LeaveBalance = "LEAVE_BALANCE";
        public const string PayrollPeriod = "PAYROLL_PERIOD";
    }

    public static class ReportCronHint
    {
        public const string Daily = "DAILY";
        public const string Weekly = "WEEKLY";
        public const string Monthly = "MONTHLY";
    }

    public static class NotificationChannel
    {
        public const string Email = "EMAIL";
        public const string Sms = "SMS";
        public const string Zalo = "ZALO";
    }

    /// <summary>Kênh của tin chờ gửi: các kênh của mẫu thông báo cộng thông báo đẩy và webhook.</summary>
    public static class OutboxChannel
    {
        public const string Email = NotificationChannel.Email;
        public const string Sms = NotificationChannel.Sms;
        public const string Zalo = NotificationChannel.Zalo;
        public const string Push = "PUSH";
        public const string Webhook = "WEBHOOK";
    }

    public static class OutboxStatus
    {
        public const string Pending = "PENDING";
        public const string Sent = "SENT";
        public const string Failed = "FAILED";
    }

    public static class SmsProvider
    {
        /// <summary>Dịch vụ eSMS.vn.</summary>
        public const string Esms = "ESMS";

        /// <summary>Cổng SMS bất kỳ nhận JSON qua HTTP POST.</summary>
        public const string Http = "HTTP";
    }
}
