namespace HrmApi.Domain.Enums;

public static class ShiftRegistrationStatus
{
    public const string Pending = "PENDING";
    public const string Scheduled = "SCHEDULED";
}

public static class ShiftSwapStatus
{
    public const string WaitingPeer = "WAITING_PEER";
    public const string Submitted = "SUBMITTED";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
}

public static class PunchSource
{
    public const string Mobile = "MOBILE";
    public const string Kiosk = "KIOSK";
    public const string Machine = "MACHINE";
}

public static class PunchAlertKind
{
    public const string MockedLocation = "MOCKED_LOCATION";
    public const string SharedDevice = "SHARED_DEVICE";
    public const string ImpossibleTravel = "IMPOSSIBLE_TRAVEL";
    public const string RepeatedCoordinates = "REPEATED_COORDINATES";
}

public static class PunchAlertStatus
{
    public const string New = "NEW";
    public const string Confirmed = "CONFIRMED";
    public const string Dismissed = "DISMISSED";
}

public static class ExpenseClaimStatus
{
    public const string Draft = "DRAFT";
    public const string Submitted = "SUBMITTED";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public const string Paid = "PAID";
}

public static class ExpenseCategory
{
    public const string Transport = "TRANSPORT";
    public const string Hotel = "HOTEL";
    public const string Meal = "MEAL";
    public const string PerDiem = "PER_DIEM";
    public const string Client = "CLIENT";
    public const string Other = "OTHER";

    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        [Transport] = "Đi lại",
        [Hotel] = "Khách sạn",
        [Meal] = "Ăn uống",
        [PerDiem] = "Phụ cấp công tác",
        [Client] = "Tiếp khách",
        [Other] = "Khác",
    };
}
