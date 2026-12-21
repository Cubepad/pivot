namespace Pivot.Core.Layout;

/// <summary>Column widths for a two-column layout; in one-column mode both widths are the full width.</summary>
public readonly record struct ColumnSplit(bool TwoColumns, double LeftWidth, double RightWidth);

/// <summary>Decides between one and two columns from the available width.</summary>
public static class ColumnLayout
{
    public const double MinLeftFraction = 0.2, MaxLeftFraction = 0.8;

    /// <summary>
    /// Two columns when <paramref name="available"/> is finite and at least <paramref name="breakpoint"/>: the width
    /// after <paramref name="spacing"/> is shared by <paramref name="leftFraction"/> (clamped to [0.2, 0.8]).
    /// Otherwise one column, with both widths equal to <paramref name="available"/>, which can be infinite.
    /// </summary>
    public static ColumnSplit Split(double available, double breakpoint, double leftFraction, double spacing)
    {
        if (!double.IsFinite(available) || available < breakpoint)
            return new ColumnSplit(false, available, available);

        var fraction = Math.Clamp(leftFraction, MinLeftFraction, MaxLeftFraction);
        var left = (available - spacing) * fraction;
        return new ColumnSplit(true, left, available - spacing - left);
    }
}
