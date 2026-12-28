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

/// <summary>How far back a search looks, by how much the league kept count of.</summary>
public enum SeasonEra { All, BoxScores, PlayByPlay }

/// <summary>Helpers for NBA season IDs in the form "2026-27".</summary>
public static class Seasons
{
    /// <summary>1946-47, the first season of the NBA (then the BAA).</summary>
    public const int FirstStartYear = 1946;
    /// <summary>1983-84: from here on every game's box score is complete, except for plus-minus.</summary>
    public const int BoxScoreStartYear = 1983;
    /// <summary>1996-97: from here on there is plus-minus and play-by-play too.</summary>
    public const int PlayByPlayStartYear = 1996;

    /// <summary>The season in progress on <paramref name="today"/>. A season starts in October.</summary>
    public static string Current(DateOnly today) =>
        Format(today.Month >= 10 ? today.Year : today.Year - 1);

    /// <summary>Every season from the current one back to 1946-47, newest first.</summary>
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

    /// <summary>Whether the season's games have play-by-play and plus-minus.</summary>
    public static bool HasPlayByPlay(string season) => StartYear(season) >= PlayByPlayStartYear;

    /// <summary>Whether the season's games have complete box scores, and so performance scores.</summary>
    public static bool HasBoxScores(string season) => StartYear(season) >= BoxScoreStartYear;

    /// <summary>The era's first season, or null for all of them.</summary>
    public static string? First(SeasonEra era) => era switch
    {
        SeasonEra.BoxScores => Format(BoxScoreStartYear), SeasonEra.PlayByPlay => Format(PlayByPlayStartYear), _ => null,
    };

    /// <summary>True from 2023-24, the first season with an NBA Cup.</summary>
    public static bool HasCup(string season) => StartYear(season) >= 2023;

    /// <summary>A career, "2003–2010"; "2018–present" for someone who is still in the league.</summary>
    /// <param name="toYear">The year the last season began, as NBA.com lists it.</param>
    public static string Career(int fromYear, int toYear, DateOnly today) =>
        toYear >= StartYear(Current(today)) ? $"{fromYear}–present" : $"{fromYear}–{toYear + 1}";

    internal static int StartYear(string season) => int.Parse(season[..4]);

    internal static string Format(int startYear) =>
        $"{startYear}-{(startYear + 1) % 100:00}";
}
