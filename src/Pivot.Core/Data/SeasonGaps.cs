namespace Pivot.Core.Data;

/// <summary>Works out what official season totals have that a player's game logs lack.</summary>
public static class SeasonGaps
{
    /// <summary>The seasons with official totals (from 1951-52) whose logs lack stats (to 1982-83).</summary>
    public static bool Has(string season) => Seasons.StartYear(season) is >= 1951 and < Seasons.BoxScoreStartYear;

    private static readonly string[] Counting = ["MIN", "REB", "OREB", "DREB", "AST", "STL", "BLK", "TOV", "PF", "FGA", "FG3M", "FG3A", "FTA"];

    /// <summary>A rate's tries and makes in one game, or in a season's totals. Null while either is unknown.</summary>
    private static readonly (string Stat, Func<Func<string, double?>, (double? Tries, double? Makes)> Of)[] Rates =
    [
        ("FG%", s => (s("FGA"), s("FGM"))),
        ("3P%", s => (s("FG3A"), s("FG3M"))),
        ("FT%", s => (s("FTA"), s("FTM"))),
        ("TS%", s => (s("FGA") + 0.44 * s("FTA"), s("PTS"))),
        ("EFG%", s => (s("FGA"), s("FGM") + 0.5 * (s("FG3M") ?? 0))),
        ("AST/TO", s => (s("TOV"), s("AST"))),
    ];

    /// <param name="logs">The player's games of the season and type.</param>
    public static IEnumerable<SeasonGap> Find(OfficialTotals official, string season, string seasonType, IReadOnlyList<PlayerGameLine> logs)
    {
        // One game off happens in the league's own numbers. More, and the two don't describe the same games.
        if (logs.Count == 0 || Math.Abs(official.Games - logs.Count) > 1) yield break;
        var team = logs.All(l => l.TeamId == logs[0].TeamId) ? logs[0].TeamId : 0;
        double? Official(string stat) => official.Stats.GetValueOrDefault(stat);

        foreach (var stat in Counting)
        {
            var known = logs.Select(l => Stats.StatTotals.Of(l, stat)).OfType<double>().ToList();
            if (known.Count < logs.Count && Official(stat) is { } total)
                yield return new SeasonGap(official.PlayerId, season, seasonType, team, stat, logs.Count - known.Count, Math.Max(0, total - known.Sum()));
        }
        foreach (var (stat, of) in Rates)
        {
            var known = logs.Select(l => of(s => Stats.StatTotals.Of(l, s))).Where(r => r is { Tries: not null, Makes: not null }).ToList();
            if (known.Count < logs.Count && of(Official) is { Tries: { } tries, Makes: { } makes })
                yield return new SeasonGap(official.PlayerId, season, seasonType, team, stat, logs.Count - known.Count,
                    Math.Max(0, tries - known.Sum(r => r.Tries!.Value)), Math.Max(0, makes - known.Sum(r => r.Makes!.Value)));
        }
    }
}
