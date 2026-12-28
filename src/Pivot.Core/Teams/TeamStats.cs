using Pivot.Core.Data;
using Pivot.Core.Stats;

namespace Pivot.Core.Teams;

public record TeamRecord(int Wins, int Losses, double? WinPct, string Streak, string Home, string Away, string LastTen);

/// <summary>One stat for one team. Rank is null when the team has no value; Tied marks a shared rank.</summary>
public record StatValue(string Key, double? Value, int? Rank, bool Tied, int Of);

public static class TeamStats
{
    const string Regular = "Regular Season";

    static readonly (string Key, bool LowerIsBetter, int Decimals)[] Stats =
    [
        ("pts", false, 1), ("opp_pts", true, 1), ("reb", false, 1), ("ast", false, 1), ("tov", true, 1),
        ("fg_pct", false, 3), ("fg3_pct", false, 3), ("ft_pct", false, 3), ("efg_pct", false, 3),
        ("ortg", false, 1), ("drtg", true, 1), ("net", false, 1), ("pace", false, 1),
    ];

    internal static List<TeamGameRow> FinalRegular(IEnumerable<TeamGameRow> games) =>
        games.Where(g => g.SeasonType == Regular && g.Pts is not null && g.OppPts is not null)
             .OrderBy(g => g.Date).ThenBy(g => g.GameId, StringComparer.Ordinal).ToList();

    static string Wl(IEnumerable<TeamGameRow> games)
    {
        int w = 0, l = 0;
        foreach (var g in games) if (g.Pts > g.OppPts) w++; else l++;
        return WinLoss.Text(w, l);
    }

    public static TeamRecord Record(IReadOnlyList<TeamGameRow> games)
    {
        var f = FinalRegular(games);
        var wins = f.Count(g => g.Pts > g.OppPts);
        var streak = "—";
        if (f.Count > 0)
        {
            var won = f[^1].Pts > f[^1].OppPts;
            var n = 0;
            for (var i = f.Count - 1; i >= 0 && (f[i].Pts > f[i].OppPts) == won; i--) n++;
            streak = (won ? "W" : "L") + n;
        }
        return new TeamRecord(wins, f.Count - wins, f.Count == 0 ? null : (double)wins / f.Count, streak,
            Wl(f.Where(g => g.IsHome)), Wl(f.Where(g => !g.IsHome)), Wl(f.Skip(Math.Max(0, f.Count - 10))));
    }

    public static IReadOnlyList<(double X, double Y)> WinPctTrend(IReadOnlyList<TeamGameRow> games)
    {
        var f = FinalRegular(games);
        var result = new List<(double, double)>(f.Count);
        var wins = 0;
        for (var i = 0; i < f.Count; i++)
        {
            if (f[i].Pts > f[i].OppPts) wins++;
            result.Add((i + 1, (double)wins / (i + 1)));
        }
        return result;
    }

    static double? Possessions(TeamGameLine l) => l.Fga - l.Oreb + l.Tov + 0.44 * l.Fta;

    static double? Ratio(double num, double den) => den > 0 ? num / den : null;

    static double? Round(double? v, int decimals) =>
        v is { } x && double.IsFinite(x) ? Math.Round(x, decimals, MidpointRounding.AwayFromZero) : null;

    static Dictionary<string, double?> TeamValues(List<TeamGameRow> games)
    {
        var n = games.Count;
        var box = games.Where(g => g.Line is not null && g.OppLine is not null).ToList();
        var b = box.Count;

        // Each number comes from the games that have it, and needs at least half of them.
        double? Mean(Func<TeamGameLine, int?> f)
        {
            var known = box.Select(g => f(g.Line!)).OfType<int>().ToList();
            return known.Count > 0 && StatTotals.Enough(known.Count, b) ? known.Average() : null;
        }
        double? Share(Func<TeamGameLine, double?> made, Func<TeamGameLine, int?> tried)
        {
            var known = box.Where(g => made(g.Line!) is not null && tried(g.Line!) is not null).ToList();
            return StatTotals.Enough(known.Count, b) ? Ratio(known.Sum(g => made(g.Line!)!.Value), known.Sum(g => (double)tried(g.Line!)!.Value)) : null;
        }
        var counted = box.Where(g => Possessions(g.Line!) + Possessions(g.OppLine!) is not null).ToList();
        if (!StatTotals.Enough(counted.Count, b)) counted = [];
        var boxPts = counted.Sum(g => (double)g.Pts!.Value);
        var boxOpp = counted.Sum(g => (double)g.OppPts!.Value);
        var poss = counted.Sum(g => (Possessions(g.Line!) + Possessions(g.OppLine!))!.Value / 2);
        var ortg = poss > 0 ? 100 * boxPts / poss : (double?)null;
        var drtg = poss > 0 ? 100 * boxOpp / poss : (double?)null;
        var minutes = counted.Sum(g => g.TeamMinutes / 5);

        return new Dictionary<string, double?>
        {
            ["pts"] = n > 0 ? games.Sum(g => (double)g.Pts!.Value) / n : null,
            ["opp_pts"] = n > 0 ? games.Sum(g => (double)g.OppPts!.Value) / n : null,
            ["reb"] = Mean(l => l.Reb),
            ["ast"] = Mean(l => l.Ast),
            ["tov"] = Mean(l => l.Tov),
            ["fg_pct"] = Share(l => l.Fgm, l => l.Fga),
            ["fg3_pct"] = Share(l => l.Fg3m, l => l.Fg3a),
            ["ft_pct"] = Share(l => l.Ftm, l => l.Fta),
            ["efg_pct"] = Share(l => l.Fgm + 0.5 * (l.Fg3m ?? 0), l => l.Fga),
            ["ortg"] = ortg,
            ["drtg"] = drtg,
            ["net"] = ortg - drtg,
            ["pace"] = poss > 0 ? Ratio(48 * poss, minutes) : null,
        };
    }

    /// <summary>Every team's stats and ranks for one season of Regular Season final games.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<StatValue>> SeasonTable(IReadOnlyList<TeamGameRow> seasonGames)
    {
        var regular = seasonGames.Where(g => g.SeasonType == Regular).ToList();
        var values = new Dictionary<int, Dictionary<string, double?>>();
        foreach (var team in regular.GroupBy(g => g.TeamId))
            values[team.Key] = TeamValues(FinalRegular(team));

        var result = new Dictionary<int, List<StatValue>>();
        foreach (var id in values.Keys) result[id] = [];

        foreach (var (key, lower, decimals) in Stats)
        {
            var rounded = values.ToDictionary(kv => kv.Key, kv => Round(kv.Value[key], decimals));
            var ranked = rounded.Where(kv => kv.Value is not null).Select(kv => kv.Value!.Value).ToList();
            foreach (var (id, v) in rounded)
            {
                if (v is not { } x) { result[id].Add(new StatValue(key, null, null, false, ranked.Count)); continue; }
                var better = ranked.Count(o => lower ? o < x : o > x);
                var same = ranked.Count(o => o == x);
                result[id].Add(new StatValue(key, x, better + 1, same > 1, ranked.Count));
            }
        }
        return result.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<StatValue>)kv.Value);
    }

    public static string RankText(int? rank, bool tied, int of)
    {
        if (rank is not { } r) return "—";
        var suffix = (r % 100) is 11 or 12 or 13 ? "th" : (r % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return $"{(tied ? "T-" : "")}{r}{suffix} of {of}";
    }
}
