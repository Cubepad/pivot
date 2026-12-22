using Pivot.Core.Data;

namespace Pivot.Core.Stats;

public sealed record StatTotals(
    int Games, double Min, int Pts, int Reb, int Oreb, int Dreb, int Ast, int Stl, int Blk, int Tov, int Pf,
    int Fgm, int Fga, int Fg3m, int Fg3a, int Ftm, int Fta, int PlusMinus,
    int TeamFga, int TeamFta, int TeamTov, double TeamMin)
{
    public static StatTotals From(IEnumerable<PlayerGameRow> rows)
    {
        int games = 0, pts = 0, reb = 0, oreb = 0, dreb = 0, ast = 0, stl = 0, blk = 0, tov = 0, pf = 0;
        int fgm = 0, fga = 0, fg3m = 0, fg3a = 0, ftm = 0, fta = 0, pm = 0, tFga = 0, tFta = 0, tTov = 0;
        double min = 0, tMin = 0;
        foreach (var r in rows)
        {
            var l = r.Line;
            min += l.Min; pts += l.Pts; reb += l.Reb; oreb += l.Oreb; dreb += l.Dreb; ast += l.Ast;
            stl += l.Stl; blk += l.Blk; tov += l.Tov; pf += l.Pf; fgm += l.Fgm; fga += l.Fga;
            fg3m += l.Fg3m; fg3a += l.Fg3a; ftm += l.Ftm; fta += l.Fta; pm += l.PlusMinus;
            if (l.Min > 0)
            {
                games++;
                tFga += r.TeamFga; tFta += r.TeamFta; tTov += r.TeamTov; tMin += r.TeamMin;
            }
        }
        return new StatTotals(games, min, pts, reb, oreb, dreb, ast, stl, blk, tov, pf, fgm, fga, fg3m, fg3a,
            ftm, fta, pm, tFga, tFta, tTov, tMin);
    }

    public double? Value(string stat, StatView view)
    {
        double total = stat switch
        {
            "PTS" => Pts, "REB" => Reb, "OREB" => Oreb, "DREB" => Dreb, "AST" => Ast, "STL" => Stl,
            "BLK" => Blk, "TOV" => Tov, "PF" => Pf, "FGM" => Fgm, "FGA" => Fga, "FG3M" => Fg3m,
            "FG3A" => Fg3a, "FTM" => Ftm, "FTA" => Fta, "MIN" => Min, "PLUS_MINUS" => PlusMinus,
            _ => throw new ArgumentException($"Unknown stat key '{stat}'", nameof(stat)),
        };
        return view switch
        {
            StatView.Totals => total,
            StatView.PerGame => Games == 0 ? null : total / Games,
            StatView.Per36 => Min <= 0 ? null : total * 36 / Min,
            _ => throw new ArgumentOutOfRangeException(nameof(view)),
        };
    }

    private static double? Ratio(double num, double den) => den == 0 ? null : num / den;

    public double? TsPct => Ts(Pts, Fga, Fta);

    /// <summary>True shooting: points per two shooting tries, free throws included. Null without a try.</summary>
    public static double? Ts(double pts, double fga, double fta) => Ratio(pts, 2 * (fga + 0.44 * fta));

    public double? EfgPct => Ratio(Fgm + 0.5 * Fg3m, Fga);
    public double? UsgPct
    {
        get
        {
            var teamDen = TeamFga + 0.44 * TeamFta + TeamTov;
            if (Min <= 0 || teamDen == 0) return null;
            return 100 * (Fga + 0.44 * Fta + Tov) * (TeamMin / 5) / (Min * teamDen);
        }
    }
    public double? AstTo => Ratio(Ast, Tov);
    public double? FgPct => Ratio(Fgm, Fga);
    public double? Fg3Pct => Ratio(Fg3m, Fg3a);
    public double? FtPct => Ratio(Ftm, Fta);
}

public static class StatKeys
{
    public static IReadOnlyList<string> Basic { get; } =
        ["PTS", "REB", "AST", "STL", "BLK", "TOV", "MIN", "FGM", "FGA", "FG3M", "FG3A", "FTM", "FTA", "OREB", "DREB", "PF", "PLUS_MINUS"];

    public static IReadOnlyList<string> Advanced { get; } = ["SCORE", "TS%", "rTS%", "EFG%", "USG%", "AST/TO"];

    public static bool LowerIsBetter(string key) => key is "TOV" or "PF";
}
