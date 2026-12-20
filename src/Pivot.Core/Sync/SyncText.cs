using System.Globalization;

namespace Pivot.Core.Sync;

/// <summary>Wording for when the last clean sync finished.</summary>
public static class SyncText
{
    public static string LastUpdated(DateTimeOffset? last, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture)
    {
        if (last is null) return "Not synced yet";

        var lastLocal = TimeZoneInfo.ConvertTime(last.Value, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var day = lastLocal.Date;

        if (day == today) return "Last updated " + lastLocal.ToString("t", culture);
        if (day == today.AddDays(-1)) return "Last updated yesterday";
        return day.Year == today.Year
            ? "Last updated " + lastLocal.ToString("d MMM", culture)
            : "Last updated " + lastLocal.ToString("d MMM yyyy", culture);
    }
}
