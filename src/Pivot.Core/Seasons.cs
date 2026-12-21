namespace Pivot.Core;

/// <summary>The season types stored with each game.</summary>
public static class SeasonTypes
{
    public const string Regular = "Regular Season";
    public const string Playoffs = "Playoffs";
    /// <summary>The NBA Cup final only. The NBA leaves it out of every season total, so it has a type of its own; the other
    /// Cup games are regular season games.</summary>
    public const string Cup = "NBA Cup";
}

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

    /// <summary>
    /// July 1, 00:00 UTC of the season's end year ("2025-26" → 2026-07-01). Data fetched on or after
    /// this moment is final for the season and need not be fetched again.
    /// </summary>
    public static DateTimeOffset FinalAfter(string season) =>
        new(StartYear(season) + 1, 7, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>True from 2023-24, the first season with an NBA Cup.</summary>
    public static bool HasCup(string season) => StartYear(season) >= 2023;

    internal static int StartYear(string season) => int.Parse(season[..4]);

    private static string Format(int startYear) =>
        $"{startYear}-{(startYear + 1) % 100:00}";
}
