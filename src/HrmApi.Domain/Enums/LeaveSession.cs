namespace HrmApi.Domain.Enums
{
    public enum LeaveSession
    {
        FULL = 1,
        AM = 2,
        PM = 3,

        /// <summary>Nghỉ theo giờ trong một ngày, dùng FromTime và ToTime.</summary>
        HOURS = 4,
    }


    public enum SaturdayPolicy
    {
        Work = 1,
        Off = 2,
        Half = 3,
    }
}
