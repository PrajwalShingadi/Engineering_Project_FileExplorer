using System.Globalization;

namespace ProjectFileTracker.Core;

/// <summary>Moments are stored in UTC. Dates the user types are stored as plain dates, so they never shift with time zones.</summary>
public static class Time
{
    public static string ToDb(DateTime utc) => utc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    public static DateTime FromDb(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    public static string ToDb(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static DateOnly DateFromDb(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Show(DateTime utc) => utc.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture);
    public static string Show(DateOnly d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
    public static string Show(DateOnly? d) => d is null ? "" : Show(d.Value);
}
