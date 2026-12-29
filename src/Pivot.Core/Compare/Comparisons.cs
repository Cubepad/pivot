using Pivot.Core.Data;
using Pivot.Core.Stats;

namespace Pivot.Core.Compare;

public static class Comparisons
{
    private const string Regular = "Regular Season";
    private const double Epsilon = 1e-9;

    private static readonly IReadOnlyList<string> RowKeys =
        [.. StatKeys.Basic, "FG%", "3P%", "FT%", .. StatKeys.Advanced];

    /// <param name="seasons">Each player's season, aligned with <paramref name="players"/>.</param>
    public static SeasonResult ThisSeason(IReadOnlyList<ComparedPlayer> players, IReadOnlyList<string> seasons, StatView view,
        string trendStat, LeagueAverages league, IReadOnlyList<SeasonFeeds.PlayerRatings?>? ratings = null)
    {
        if (seasons.Count != players.Count)
            throw new ArgumentException("One season per player is required.", nameof(seasons));
        var seasonRows = players
            .Select((p, i) => p.Games.Where(g => g.Season == seasons[i] && g.SeasonType == Regular).ToList())
            .ToList();
        var lastTen = players.Select((p, n) =>
        {
            var games = p.Games
                .Where(g => g.Season == seasons[n] && g.Line.Played)
                .OrderBy(g => g.Date).ThenBy(g => g.Line.GameId, StringComparer.Ordinal)
                .TakeLast(10)
                .ToList();
            var last = new List<(double X, double Y)>();
            for (var i = 0; i < games.Count; i++)
            {
                var y = RowValue([games[i]], trendStat, StatView.Totals, league);
                if (y is not null) last.Add((i + 1, y.Value));
            }
            return new Series(p.PlayerId, p.Name, last);
        }).ToList();

        var rows = BuildRows(seasonRows, view, league, players.Select((p, i) => Gaps(p, Regular, seasons[i])).ToList());
        if (ratings is not null && ratings.Any(r => r is not null))
        {
            StatRow Rated(string key, Func<SeasonFeeds.PlayerRatings, double> value)
            {
                var values = ratings.Select(r => r is null ? (double?)null : value(r)).ToList();
                return new StatRow(key, values, Leaders(key, values));
            }
            // NBA.com counts every play for its usage; Pivot's is an estimate from box scores, and the two don't mix.
            if (ratings.All(r => r is not null)) rows[rows.FindIndex(r => r.Key == "USG%")] = Rated("USG%", r => r.Usage);
            rows.AddRange([Rated("OFF_RTG", r => r.Off), Rated("DEF_RTG", r => r.Def), Rated("NET_RTG", r => r.Net)]);
        }
        return new SeasonResult(rows, seasonRows.Select(r => StatTotals.From(r).Games).ToList(), lastTen);
    }

    public static HeadToHeadResult HeadToHead(IReadOnlyList<ComparedPlayer> players, StatView view, LeagueAverages league)
    {
        if (players.Count < 2)
            return new HeadToHeadResult(BuildRows(players.Select(_ => (IReadOnlyList<PlayerGameRow>)[]).ToList(), view, league), []);

        var byGame = players
            .Select(p => p.Games.Where(g => g.SeasonType != SeasonTypes.Cup).GroupBy(g => g.Line.GameId).ToDictionary(x => x.Key, x => x.First()))
            .ToList();

        var games = new List<(H2HGame Game, PlayerGameRow[] Rows)>();
        foreach (var id in byGame[0].Keys)
        {
            if (!byGame.All(d => d.ContainsKey(id))) continue;
            var rows = byGame.Select(d => d[id]).ToArray();
            var teams = rows.Select(r => r.Line.TeamId).ToList();
            if (teams.Distinct().Count() < 2) continue;
            var first = rows[0];
            games.Add((new H2HGame(id, first.Date, first.Season, first.SeasonType, teams,
                rows.Select(r => (int?)r.Line.Pts).ToList()), rows));
        }

        var ordered = games.OrderBy(g => g.Game.Date).ThenBy(g => g.Game.GameId, StringComparer.Ordinal).ToList();
        var shared = players.Select((_, i) => (IReadOnlyList<PlayerGameRow>)ordered.Select(g => g.Rows[i]).ToList()).ToList();
        return new HeadToHeadResult(BuildRows(shared, view, league), ordered.Select(g => g.Game).ToList());
    }

    public static CareerResult Career(IReadOnlyList<ComparedPlayer> players, StatView view, string seasonType, string chartStat,
        LeagueAverages league)
    {
        var typed = players.Select(p => p.Games.Where(g => g.SeasonType == seasonType).ToList()).ToList();

        // Players without games are deliberately ignored: they have no points, so they must not force the fallback.
        var useAge = players.Select((p, i) => (p, i)).Where(x => typed[x.i].Count > 0).All(x => x.p.BirthDate is not null);

        var series = players.Select((p, i) =>
        {
            var points = new List<(double X, double Y)>();
            var seasons = typed[i].GroupBy(g => g.Season).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
            for (var n = 0; n < seasons.Count; n++)
            {
                var y = RowValue(seasons[n].ToList(), chartStat, StatView.PerGame, league, Gaps(p, seasonType, seasons[n].Key));
                if (y is null) continue;
                if (useAge)
                {
                    // An unparseable season has no age; skip it rather than plot an index among ages.
                    if (Ages.AgeInSeason(p.BirthDate, seasons[n].Key) is { } age) points.Add((age, y.Value));
                }
                else points.Add((n + 1, y.Value));
            }
            return new Series(p.PlayerId, p.Name, points);
        }).ToList();

        var partial = players.Where(p => p.Partial).Select(p => p.PlayerId).ToList();
        return new CareerResult(BuildRows(typed, view, league, players.Select(p => Gaps(p, seasonType, null)).ToList()), series,
            useAge ? CareerAxis.Age : CareerAxis.SeasonOfCareer, partial);
    }

    /// <summary>Value of any row key (basic, percentage or advanced) over one player's rows. Null if there is no data.</summary>
    internal static double? RowValue(IReadOnlyList<PlayerGameRow> rows, string key, StatView view, LeagueAverages league, IReadOnlyList<SeasonGap>? gaps = null)
        => RowValue(StatTotals.From(rows, gaps), rows, key, view, league, gaps);

    private static IReadOnlyList<SeasonGap> Gaps(ComparedPlayer player, string seasonType, string? season) =>
        (player.Gaps ?? []).Where(g => g.SeasonType == seasonType && (season is null || g.Season == season)).ToList();

    private static double? RowValue(StatTotals t, IReadOnlyList<PlayerGameRow> rows, string key, StatView view, LeagueAverages league, IReadOnlyList<SeasonGap>? gaps)
    {
        if (t.Games == 0) return null;
        return key switch
        {
            "FG%" => t.FgPct,
            "3P%" => t.Fg3Pct,
            "FT%" => t.FtPct,
            "SCORE" => Scores.PerformanceScore.Average(rows.Select(r => r.Score)),
            "TS%" => t.TsPct,
            "rTS%" => league.RelativeTs(rows, gaps),
            "EFG%" => t.EfgPct,
            "USG%" => t.UsgPct,
            "AST/TO" => t.AstTo,
            _ => t.Value(key, view),
        };
    }

    /// <summary>One row per key; <paramref name="rows"/> holds each player's games behind their column.</summary>
    private static List<StatRow> BuildRows(IReadOnlyList<IReadOnlyList<PlayerGameRow>> rows, StatView view, LeagueAverages league,
        IReadOnlyList<IReadOnlyList<SeasonGap>>? gaps = null)
    {
        var totals = rows.Select((r, i) => StatTotals.From(r, gaps?[i])).ToList();
        return RowKeys.Select(key =>
        {
            var values = totals.Select((t, i) => RowValue(t, rows[i], key, view, league, gaps?[i])).ToList();
            return new StatRow(key, values, Leaders(key, values));
        }).ToList();
    }

    private static List<int> Leaders(string key, IReadOnlyList<double?> values)
    {
        var present = values.Select((v, i) => (v, i)).Where(x => x.v.HasValue).ToList();
        if (present.Count < 2) return [];
        var best = StatKeys.LowerIsBetter(key) ? present.Min(x => x.v!.Value) : present.Max(x => x.v!.Value);
        return present.Where(x => Math.Abs(x.v!.Value - best) <= Epsilon).Select(x => x.i).ToList();
    }
}
