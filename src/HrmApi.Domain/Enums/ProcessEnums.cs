namespace HrmApi.Domain.Enums
{
    public static class ProcessKind
    {
        public const string Onboarding = "ONBOARDING";
        public const string Offboarding = "OFFBOARDING";
        public static readonly IReadOnlyList<string> All = [Onboarding, Offboarding];
    }

    public static class ProcessStatus
    {
        public const string Open = "OPEN";
        public const string Done = "DONE";
        public const string Cancelled = "CANCELLED";
    }

    public static class ProcessAssignee
    {
        public const string Employee = "EMPLOYEE";
        public const string Manager = "MANAGER";
        public const string Hr = "HR";
        public const string Person = "PERSON";
        public static readonly IReadOnlyList<string> All = [Employee, Manager, Hr, Person];
    }

    public static class ProcessAction
    {
        public const string None = "NONE";
        public const string ReturnAssets = "RETURN_ASSETS";
        public const string LockAccount = "LOCK_ACCOUNT";
    }
}
