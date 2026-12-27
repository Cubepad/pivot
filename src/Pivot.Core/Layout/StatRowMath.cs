namespace Pivot.Core.Layout;

/// <summary>Column widths of a stat table row: a name, then equal number cells that share the rest of the width.</summary>
public static class StatRowMath
{
    public const double MinName = 150;
    public const double MinCell = 46;
    public const double MaxCell = 110;
    private const double MaxGrowth = 2.2;

    /// <summary>The narrowest row that shows every cell without squeezing.</summary>
    public static double MinWidth(int cells, double minName = MinName) => minName + cells * MinCell;

    /// <summary>
    /// The cells take about two thirds of the row, each between <see cref="MinCell"/> and <see cref="MaxCell"/>; the name
    /// gets the rest. A row narrower than <see cref="MinWidth"/> squeezes cells rather than overlapping them.
    /// </summary>
    public static (double Name, double Cell) Fit(double width, int cells, double minName = MinName)
    {
        if (!double.IsFinite(width) || width < 0) width = MinWidth(cells);
        if (cells <= 0) return (width, 0);
        var cell = width < minName + cells * MinCell
            ? Math.Max(0, width - Math.Min(minName, width * 0.35)) / cells
            : Math.Clamp(width * 0.68 / cells, MinCell, Math.Min(MaxCell, (width - minName) / cells));
        return (width - cell * cells, cell);
    }

    /// <summary>
    /// The same for columns as wide as each needs, given their least widths together: they grow by one factor up to three
    /// fifths of the row and never far apart, or shrink by one when even those don't fit.
    /// </summary>
    public static (double Name, double Factor) Fit(double width, double columns, double minName)
    {
        if (!double.IsFinite(width) || width < 0) width = minName + columns;
        if (columns <= 0) return (width, 1);
        var cells = width < minName + columns
            ? Math.Max(0, width - Math.Min(minName, width * 0.35))
            : Math.Min(Math.Clamp(width * 0.6, columns, width - minName), columns * MaxGrowth);
        return (width - cells, cells / columns);
    }
}
