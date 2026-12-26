namespace VitalQ.BusinessLogic.Common;

/// <summary>
/// Resolves clinic calendar-day boundaries in India Standard Time (IST, UTC+5:30)
/// while keeping all persisted database timestamps strictly in UTC.
/// </summary>
public static class ClinicTime
{
    private static readonly TimeZoneInfo IndiaTimeZone = ResolveIndiaTimeZone();

    private static TimeZoneInfo ResolveIndiaTimeZone()
    {
        // Linux containers (Azure/Docker) use IANA IDs; Windows uses Windows TZ IDs
        foreach (var id in new[] { "Asia/Kolkata", "India Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }

        return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromMinutes(330), "India Standard Time", "IST");
    }

    /// <summary>
    /// Returns the UTC start (inclusive) and UTC end (exclusive) of the clinic day in IST.
    /// Example: 2026-12-26 IST runs from 2026-12-25 18:30:00Z to 2026-12-26 18:30:00Z.
    /// </summary>
    public static DateTime GetTodayIndiaDate(DateTime? referenceUtc = null)
    {
        var utcNow = referenceUtc ?? DateTime.UtcNow;
        var utcKind = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(utcKind, IndiaTimeZone).Date;
    }

    public static (DateTime TodayStartUtc, DateTime TomorrowStartUtc) GetTodayUtcRange(DateTime? referenceUtc = null)
    {
        var indiaDate = GetTodayIndiaDate(referenceUtc);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(indiaDate, DateTimeKind.Unspecified), IndiaTimeZone);
        return (startUtc, startUtc.AddDays(1));
    }
}
