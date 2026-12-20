using Pivot.Core.Data;

namespace Pivot.Core.Stats;

/// <summary>
/// League-wide true shooting (a fraction) for each season and season type, from every team game line.
/// Used to put a player's TS% in context as rTS%: player TS% minus league TS%.
/// </summary>
public sealed record LeagueAverages(IReadOnlyDictionary<(string Season, string SeasonType), double> TsPct)
{
    public static LeagueAverages Empty { get; } = new(new Dictionary<(string Season, string SeasonType), double>());

    public double? Ts(string season, string seasonType) =>
        TsPct.TryGetValue((season, seasonType), out var ts) ? ts : null;

    /// <summary>
    /// The player's TS% over <paramref name="rows"/> minus the league TS% weighted by the player's true-shooting attempts
    /// (FGA + 0.44 × FTA) in each row. Null when there are no attempts, or when a row with attempts has no league figure.
    /// </summary>
    public double? RelativeTs(IEnumerable<PlayerGameRow> rows)
    {
        double pts = 0, attempts = 0, weighted = 0;
        foreach (var r in rows)
        {
            var tsa = r.Line.Fga + 0.44 * r.Line.Fta;
            pts += r.Line.Pts;
            if (tsa <= 0) continue;
            if (Ts(r.Season, r.SeasonType) is not { } league) return null;
            attempts += tsa;
            weighted += tsa * league;
        }
        if (attempts <= 0) return null;
        return pts / (2 * attempts) - weighted / attempts;
    }
}
