using Pivot.Core.ViewModels;

namespace Pivot.Core.Stats;

/// <summary>The column a table of a team's players is sorted by. The performance score comes first until another is picked.</summary>
public readonly record struct PlayerSort(string Key, bool Descending)
{
    public static readonly PlayerSort Default = new("SCORE", true);

    /// <summary>Another column starts with its highest first; the same one again turns the order round.</summary>
    public PlayerSort By(string key) => new(key, key != Key || !Descending);

    /// <summary>The column's heading, with an arrow when the table is sorted by it.</summary>
    public string Heading(string key, string label) => key != Key ? label : label + (Descending ? " \u2193" : " \u2191");

    public IReadOnlyList<BoxRow> Order(IEnumerable<BoxRow> rows) => Order(rows, Value);

    public IReadOnlyList<RosterRow> Order(IEnumerable<RosterRow> rows) => Order(rows, Value);

    /// <summary>Players without the number (no score, no shots) come last either way; equal ones keep the most minutes first.</summary>
    private IReadOnlyList<T> Order<T>(IEnumerable<T> rows, Func<T, string, double?> value)
    {
        var (key, sign) = (Key, Descending ? -1 : 1);
        return rows.Select(r => (Row: r, Value: value(r, key), Minutes: value(r, "MIN") ?? 0))
            .OrderBy(r => r.Value is null).ThenBy(r => sign * (r.Value ?? 0)).ThenByDescending(r => r.Minutes)
            .Select(r => r.Row).ToList();
    }

    private static double? Value(BoxRow r, string key)
    {
        if (key == "SCORE") return r.Score;
        if (r.Line is not { } l) return null;
        // A made shot counts most; with as many made, fewer tries come first.
        static double Shots(int made, int tried) => made - tried / 1000.0;
        return key switch
        {
            "MIN" => l.Min, "PTS" => l.Pts, "REB" => l.Reb, "AST" => l.Ast, "STL" => l.Stl, "BLK" => l.Blk, "TOV" => l.Tov, "PF" => l.Pf,
            "FG" => Shots(l.Fgm, l.Fga), "3PT" => Shots(l.Fg3m, l.Fg3a), "FT" => Shots(l.Ftm, l.Fta), "TS%" => StatTotals.Ts(l.Pts, l.Fga, l.Fta), "PM" => l.PlusMinus,
            _ => null,
        };
    }

    private static double? Value(RosterRow r, string key)
    {
        if (key == "SCORE") return r.Score;
        if (r.Line is not { } l) return null;
        double n = Math.Max(1, l.Games);
        return key switch
        {
            "GP" => l.Games, "MIN" => l.Min / n, "PTS" => l.Pts / n, "REB" => l.Reb / n, "AST" => l.Ast / n, "PM" => l.PlusMinus / n,
            "FG%" => l.Fga == 0 ? null : (double)l.Fgm / l.Fga, "3P%" => l.Fg3a == 0 ? null : (double)l.Fg3m / l.Fg3a,
            _ => null,
        };
    }
}
