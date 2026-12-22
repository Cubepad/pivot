using System.Globalization;

namespace Pivot.Core.Sync;

/// <summary>Wording for when the stats last finished updating: "just now", minutes for an hour, then the time or the day.</summary>
public static class SyncText
{
    public static string LastUpdated(DateTimeOffset? last, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture)
    {
        if (last is null) return "Not synced yet";

        var lastLocal = TimeZoneInfo.ConvertTime(last.Value, zone);
        var age = now - last.Value;
        if (age >= TimeSpan.Zero && age < TimeSpan.FromMinutes(1)) return "Stats updated just now";
        if (age >= TimeSpan.Zero && age < TimeSpan.FromHours(1)) return $"Stats updated {(int)age.TotalMinutes} min ago";

        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var day = lastLocal.Date;

        if (day == today) return "Stats updated " + lastLocal.ToString("t", culture);
        if (day == today.AddDays(-1)) return "Stats updated yesterday";
        return day.Year == today.Year
            ? "Stats updated " + lastLocal.ToString("d MMM", culture)
            : "Stats updated " + lastLocal.ToString("d MMM yyyy", culture);
    }
}
