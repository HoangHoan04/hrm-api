namespace HrmApi.Application.Common.Interfaces
{
    public interface IWebhookDeliveryService
    {
        /// <summary>Xếp sự kiện vào hàng đợi cho mọi webhook đang đăng ký. Không ném lỗi, để không chặn nghiệp vụ chính.</summary>
        Task PublishAsync(string eventType, object payload, CancellationToken cancellationToken = default);
    }

    public static class WebhookEventTypes
    {
        public const string EmployeeCreated = "EMPLOYEE.CREATED";
        public const string EmployeeUpdated = "EMPLOYEE.UPDATED";
        public const string EmployeeActivated = "EMPLOYEE.ACTIVATED";
        public const string EmployeeDeactivated = "EMPLOYEE.DEACTIVATED";
        public const string LeaveDecided = "LEAVE.DECIDED";
        public const string OvertimeDecided = "OVERTIME.DECIDED";
        public const string ContractExpiring = "CONTRACT.EXPIRING";
        public const string PayrollPeriodFinalized = "PAYROLL.PERIOD_FINALIZED";
        public const string Test = "WEBHOOK.TEST";

        /// <summary>Các sự kiện có thể đăng ký.</summary>
        public static readonly IReadOnlyList<string> All =
        [
            EmployeeCreated, EmployeeUpdated, EmployeeActivated, EmployeeDeactivated,
            LeaveDecided, OvertimeDecided, ContractExpiring, PayrollPeriodFinalized,
        ];
    }
}
