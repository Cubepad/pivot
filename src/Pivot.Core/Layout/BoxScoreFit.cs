namespace Pivot.Core.Layout;

/// <summary>The columns a box score gives up when it is short of width, the first one first.</summary>
[Flags]
public enum BoxHidden { None = 0, PlusMinus = 1, Minutes = 2, Threes = 4 }

/// <summary>
/// How a team's box score fits its card. A roomy one has big numbers, whole names and every button in the row; a compact one has
/// smaller ones and one "…" button, and leaves out the columns that don't fit, so that two teams still go side by side in a medium
/// window. Every column has room for the team's totals, which are the widest thing in it.
/// </summary>
/// <param name="ShortNames">"D. Booker", where the whole names would mostly be cut off.</param>
public readonly record struct BoxScoreFit(bool Compact, bool ShortNames, BoxHidden Hidden = BoxHidden.None)
{
    /// <summary>The card's own padding and border around the columns.</summary>
    public const double Frame = 34;
    public const double Gap = 16;
    /// <summary>The name shares its column with up to three buttons, and still shows whole.</summary>
    public const double RoomyName = 230;

    // SCORE, MIN, PTS, REB, AST, FG, 3PT and +/−, then what "More stats" adds: FT, TS%, STL, BLK, TOV and PF.
    private static readonly double[] Small = [52, 36, 42, 40, 40, 52, 52, 40, 52, 48, 38, 38, 40, 32];
    private static readonly double[] Big = [54, 40, 46, 44, 44, 60, 60, 46, 60, 56, 42, 42, 44, 36];
    private const int Main = 8;
    private const double ShortName = 88, MoreButton = 30, SaveButton = 28, WholeName = 150;

    // In the order they go, with their place among the columns and the heading that sorts by them.
    private static readonly (BoxHidden Column, int At, string Sort)[] Spare = [(BoxHidden.PlusMinus, 7, "PM"), (BoxHidden.Minutes, 1, "MIN"), (BoxHidden.Threes, 6, "3PT")];

    /// <summary>The least widths of all the columns, whether they show or not.</summary>
    public static IReadOnlyList<double> ColumnsOf(bool compact) => compact ? Small : Big;

    /// <summary>The least the name column gets.</summary>
    /// <param name="saves">Its performances can be saved, which takes a button.</param>
    public static double NameOf(bool compact, bool saves) => !compact ? RoomyName : ShortName + MoreButton + (saves ? SaveButton : 0);

    /// <summary>The narrowest these columns go, without the card's frame.</summary>
    /// <param name="more">With "More stats" on, which leaves nothing out.</param>
    /// <param name="fouls">The fouls show without it too.</param>
    public double MinWidth(bool more, bool fouls, bool saves) => NameOf(Compact, saves) + Cells(Compact, more, fouls, Hidden);

    /// <summary>The page width from which the two teams go side by side: up to two columns can go for that.</summary>
    public static double Breakpoint(bool more, bool fouls, bool saves) =>
        2 * (new BoxScoreFit(true, true, more ? BoxHidden.None : BoxHidden.PlusMinus | BoxHidden.Minutes).MinWidth(more, fouls, saves) + Frame) + Gap;

    /// <summary>What fits a page this wide.</summary>
    /// <param name="sort">The heading the players are sorted by. Its column stays.</param>
    public static BoxScoreFit For(double width, bool more, bool fouls, bool saves, string sort = "")
    {
        var row = (width >= Breakpoint(more, fouls, saves) ? (width - Gap) / 2 : width) - Frame;
        if (row >= default(BoxScoreFit).MinWidth(more, fouls, saves)) return default;
        var fit = new BoxScoreFit(true, false);
        foreach (var (column, _, key) in Spare)
            if (!more && key != sort && row < fit.MinWidth(more, fouls, saves)) fit = fit with { Hidden = fit.Hidden | column };
        var name = StatRowMath.Fit(row, Cells(true, more, fouls, fit.Hidden), NameOf(true, saves)).Name;
        return fit with { ShortNames = name - MoreButton - (saves ? SaveButton : 0) < WholeName };
    }

    private static double Cells(bool compact, bool more, bool fouls, BoxHidden hidden)
    {
        var columns = ColumnsOf(compact);
        return (more ? columns.Sum() : columns.Take(Main).Sum() + (fouls ? columns[^1] : 0)) - Spare.Where(s => hidden.HasFlag(s.Column)).Sum(s => columns[s.At]);
    }
}
