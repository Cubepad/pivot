using Pivot.Core.Data;
using Pivot.Core.Scores;
using Pivot.Core.Stats;

namespace Pivot.Core.Players;

/// <summary>A player's averages over part of a season: home games, wins, one month.</summary>
public sealed record PlayerSplit(string Group, string Label, int Games, double? Score, double? Pts, double? Reb, double? Ast, double? TsPct);

/// <summary>A player's best single game in one stat, and how many games reached it.</summary>
public sealed record CareerHigh(string Stat, string Label, double Value, string GameId, DateOnly Date, string Matchup, int Times);

public static class PlayerBreakdown
{
    private static readonly string[] MonthNames =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    /// <summary>Home and away, wins and losses, then month by month. Parts without a game are left out.</summary>
    public static IReadOnlyList<PlayerSplit> Splits(IReadOnlyList<PlayerGameRow> season)
    {
        var played = season.Where(g => g.Line.Min > 0).OrderBy(g => g.Date).ToList();
        IEnumerable<(string, string, List<PlayerGameRow>)> parts =
        [
            ("Location", "Home", played.Where(g => g.IsHome).ToList()),
            ("Location", "Away", played.Where(g => !g.IsHome).ToList()),
            ("Result", "Wins", played.Where(g => g.Won).ToList()),
            ("Result", "Losses", played.Where(g => !g.Won).ToList()),
            .. played.GroupBy(g => (g.Date.Year, g.Date.Month)).Select(m => ("Month", MonthNames[m.Key.Month - 1], m.ToList())),
        ];
        return parts.Where(p => p.Item3.Count > 0).Select(p =>
        {
            var t = StatTotals.From(p.Item3);
            return new PlayerSplit(p.Item1, p.Item2, t.Games, PerformanceScore.Average(p.Item3.Select(g => g.Score)),
                t.Value("PTS", StatView.PerGame), t.Value("REB", StatView.PerGame), t.Value("AST", StatView.PerGame), t.TsPct);
        }).ToList();
    }

    /// <summary>The best game of each stat over every kind of game, the latest when several share it. A stat never recorded is left out.</summary>
    public static IReadOnlyList<CareerHigh> Highs(IReadOnlyList<PlayerGameRow> games, Func<PlayerGameRow, string> matchup)
    {
        var stats = new (string Stat, string Label, Func<PlayerGameRow, double?> Value)[]
        {
            ("SCORE", "Performance score", g => g.Score), ("PTS", "Points", g => g.Line.Pts), ("REB", "Rebounds", g => g.Line.Reb),
            ("AST", "Assists", g => g.Line.Ast), ("STL", "Steals", g => g.Line.Stl), ("BLK", "Blocks", g => g.Line.Blk), ("FG3M", "Threes made", g => g.Line.Fg3m),
        };
        var highs = new List<CareerHigh>();
        foreach (var (stat, label, value) in stats)
        {
            var best = games.Max(value) ?? 0;
            if (best <= 0) continue;
            var reached = games.Where(g => value(g) == best).ToList();
            var latest = reached.MaxBy(g => g.Date)!;
            highs.Add(new CareerHigh(stat, label, best, latest.Line.GameId, latest.Date, matchup(latest), reached.Count));
        }
        return highs;
    }

    /// <summary>
    /// The teams of a season's games, the one the player had most games for first, then the others. Teams with as many games
    /// keep the order the player joined them in.
    /// </summary>
    public static IReadOnlyList<IGrouping<int, PlayerGameRow>> ByTeam(IEnumerable<PlayerGameRow> season) =>
        season.GroupBy(g => g.Line.TeamId).OrderByDescending(t => t.Count(g => g.Line.Min > 0)).ToList();
}
