namespace Pivot.Core;

/// <summary>Helpers for NBA season IDs in the form "2026-27".</summary>
public static class Seasons
{
    public const int FirstStartYear = 1996;

    /// <summary>The season in progress on <paramref name="today"/>. A season starts in October.</summary>
    public static string Current(DateOnly today) =>
        Format(today.Month >= 10 ? today.Year : today.Year - 1);

    /// <summary>Every season from the current one back to 1996-97, newest first.</summary>
    public static IReadOnlyList<string> All(DateOnly today)
    {
        var currentStart = StartYear(Current(today));
        var seasons = new List<string>();
        for (var year = currentStart; year >= FirstStartYear; year--)
            seasons.Add(Format(year));
        return seasons;
    }

    private static int StartYear(string season) => int.Parse(season[..4]);

    private static string Format(int startYear) =>
        $"{startYear}-{(startYear + 1) % 100:00}";
}
