namespace HrmApi.Domain.Enums
{
    /// <summary>Tiến độ ký hợp đồng ở nhà cung cấp eContract.</summary>
    public static class ESignStatus
    {
        public const string Sent = "SENT";
        public const string Partial = "PARTIAL";
        public const string Signed = "SIGNED";
        public const string Declined = "DECLINED";
        public const string Expired = "EXPIRED";
        public const string Failed = "FAILED";

        public static readonly IReadOnlyList<string> Results = [Partial, Signed, Declined, Expired, Failed];
        public static readonly IReadOnlyList<string> Waiting = [Sent, Partial];
    }
}
