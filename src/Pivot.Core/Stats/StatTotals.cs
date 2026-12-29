using Pivot.Core.Data;

namespace Pivot.Core.Stats;

/// <summary>
/// A player's stats added up over some games. Before 1983-84 some games lack some stats, so every stat remembers how many
/// games it is known for: an average is over those games, and a stat that most games lack has no value at all. The league's
/// official season totals fill the missing games in where there are any (<see cref="SeasonGap"/>).
/// </summary>
public sealed class StatTotals
{
    /// <summary>A stat's sum, and the games it is from. For a rate the sum is the tries, and Made the makes.</summary>
    private struct Tally
    {
        public double Sum, Made;
        public int Known;
    }

    private static readonly string[] Rates = ["FG%", "3P%", "FT%", "TS%", "EFG%", "AST/TO"];
    private static readonly string[] Keys = [.. StatKeys.Basic, .. Rates];
    private static readonly int Basic = StatKeys.Basic.Count;
    private static readonly int Minutes = Array.IndexOf(Keys, "MIN");

    private readonly Tally[] _all = new Tally[Keys.Length];
    // Per 36 minutes, from the games that have both the stat (Made) and minutes (Sum).
    private readonly Tally[] _timed = new Tally[Basic];

    // Usage: the possessions used and the minutes, of the team and of the player, from the games that have all four.
    private double _teamPossessions, _teamMinutes, _own, _ownMinutes;
    private int _usageGames;

    private StatTotals() { }

    /// <summary>Games played: with minutes, or with nobody knowing how many.</summary>
    public int Games { get; private set; }

    /// <param name="gaps">Official figures for the games' missing stats. Only for whole seasons: <paramref name="rows"/> must hold all of the player's games of theirs.</param>
    public static StatTotals From(IEnumerable<PlayerGameRow> rows, IEnumerable<SeasonGap>? gaps = null)
    {
        var t = new StatTotals();
        var line = new double?[Basic];
        foreach (var r in rows)
        {
            var l = r.Line;
            Read(l, line);
            var played = l.Played ? 1 : 0;
            t.Games += played;
            for (var i = 0; i < Basic; i++)
            {
                Add(ref t._all[i], line[i], line[i], played);
                Add(ref t._timed[i], l.Min, line[i], played);
            }
            for (var i = Basic; i < Keys.Length; i++)
            {
                var (tries, makes) = Rate(Keys[i], l);
                Add(ref t._all[i], tries, makes, played);
            }
            if (played > 0)
            {
                var team = r.TeamFga + 0.44 * r.TeamFta + r.TeamTov;
                t.AddUsage(team, r.TeamMin, l.Fga + 0.44 * l.Fta + l.Tov, l.Min);
            }
        }
        foreach (var g in gaps ?? [])
        {
            var i = Array.IndexOf(Keys, g.Stat);
            if (i < 0) continue;
            t._all[i].Sum += g.Value;
            t._all[i].Made += g.Made;
            t._all[i].Known += g.Games;
        }
        return t;
    }

    private static void Add(ref Tally t, double? sum, double? made, int played)
    {
        if (sum is not { } s || made is not { } m) return;
        t.Sum += s;
        t.Made += m;
        t.Known += played;
    }

    private void AddUsage(double? team, double? teamMinutes, double? own, double? minutes)
    {
        if (team is not { } tp || teamMinutes is not { } tm || own is not { } o || minutes is not { } m) return;
        (_teamPossessions, _teamMinutes, _own, _ownMinutes) = (_teamPossessions + tp, _teamMinutes + tm, _own + o, _ownMinutes + m);
        _usageGames++;
    }

    /// <summary>The line's numbers in the order of <see cref="StatKeys.Basic"/>.</summary>
    private static void Read(PlayerGameLine l, double?[] into)
    {
        for (var i = 0; i < Basic; i++) into[i] = Of(l, Keys[i]);
    }

    /// <summary>One basic stat of a line; null when nobody recorded it.</summary>
    public static double? Of(PlayerGameLine l, string stat) => stat switch
    {
        "PTS" => l.Pts, "REB" => l.Reb, "OREB" => l.Oreb, "DREB" => l.Dreb, "AST" => l.Ast, "STL" => l.Stl,
        "BLK" => l.Blk, "TOV" => l.Tov, "PF" => l.Pf, "FGM" => l.Fgm, "FGA" => l.Fga, "FG3M" => l.Fg3m,
        "FG3A" => l.Fg3a, "FTM" => l.Ftm, "FTA" => l.Fta, "MIN" => l.Min, "PLUS_MINUS" => l.PlusMinus,
        _ => throw new ArgumentException($"Unknown stat key '{stat}'", nameof(stat)),
    };

    /// <summary>A rate's tries and makes. Threes nobody recorded were never taken: the line came in with the stat, in 1979-80.</summary>
    private static (double? Tries, double? Makes) Rate(string rate, PlayerGameLine l) => rate switch
    {
        "FG%" => (l.Fga, l.Fgm),
        "3P%" => (l.Fg3a, l.Fg3m),
        "FT%" => (l.Fta, l.Ftm),
        "TS%" => (l.Fga + 0.44 * l.Fta, l.Pts),
        "EFG%" => (l.Fga, l.Fgm + 0.5 * (l.Fg3m ?? 0)),
        _ => (l.Tov, l.Ast),
    };

    /// <summary>Whether enough of the games have the stat to say anything with it: at least half of them.</summary>
    public static bool Enough(int known, int games) => known * 2 >= games;

    /// <summary>
    /// The stat's total, average a game or per 36 minutes. Null when most of the games lack it. A total counts what is known.
    /// </summary>
    public double? Value(string stat, StatView view)
    {
        var i = Array.IndexOf(Keys, stat);
        if (i < 0 || i >= Basic) throw new ArgumentException($"Unknown stat key '{stat}'", nameof(stat));
        var t = _all[i];
        if (!Enough(t.Known, Games)) return null;
        switch (view)
        {
            case StatView.Totals: return t.Sum;
            case StatView.PerGame: return t.Known == 0 ? null : t.Sum / t.Known;
            case StatView.Per36:
                if (t.Known >= Games && _all[Minutes].Known >= Games) return _all[Minutes].Sum <= 0 ? null : t.Sum * 36 / _all[Minutes].Sum;
                return !Enough(_timed[i].Known, Games) || _timed[i].Sum <= 0 ? null : _timed[i].Made * 36 / _timed[i].Sum;
            default: throw new ArgumentOutOfRangeException(nameof(view));
        }
    }

    private double? Rate(string rate, double tries = 1)
    {
        var t = _all[Array.IndexOf(Keys, rate)];
        return !Enough(t.Known, Games) || t.Sum == 0 ? null : t.Made / (tries * t.Sum);
    }

    /// <summary>True shooting: points per two shooting tries, free throws included. Null without a try, or without knowing them.</summary>
    public static double? Ts(double? pts, double? fga, double? fta) => 2 * (fga + 0.44 * fta) is { } tries and not 0 ? pts / tries : null;

    public double? TsPct => Rate("TS%", 2);
    public double? EfgPct => Rate("EFG%");
    public double? AstTo => Rate("AST/TO");
    public double? FgPct => Rate("FG%");
    public double? Fg3Pct => Rate("3P%");
    public double? FtPct => Rate("FT%");

    public double? UsgPct => !Enough(_usageGames, Games) || _ownMinutes <= 0 || _teamPossessions == 0 ? null
        : 100 * _own * (_teamMinutes / 5) / (_ownMinutes * _teamPossessions);
}

public static class StatKeys
{
    public static IReadOnlyList<string> Basic { get; } =
        ["PTS", "REB", "AST", "STL", "BLK", "TOV", "MIN", "FGM", "FGA", "FG3M", "FG3A", "FTM", "FTA", "OREB", "DREB", "PF", "PLUS_MINUS"];

    public static IReadOnlyList<string> Advanced { get; } = ["SCORE", "TS%", "rTS%", "EFG%", "USG%", "AST/TO"];

    public static bool LowerIsBetter(string key) => key is "TOV" or "PF" or "DEF_RTG";
}
