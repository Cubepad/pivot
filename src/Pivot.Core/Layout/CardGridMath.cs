namespace Pivot.Core.Layout;

/// <summary>How many card columns fit, and how wide each card is.</summary>
public readonly record struct CardGrid(int Columns, double CardWidth);

/// <summary>Column maths for a grid of equal cards that always fills the available width.</summary>
public static class CardGridMath
{
    public const double MinWidth = 360;

    /// <summary>
    /// As many columns as fit at <paramref name="minWidth"/>, sharing the whole width. With fewer cards than that, the
    /// cards widen to fill the row, up to twice the minimum: two games span the row, but one never becomes a banner.
    /// A width of 0 or less, NaN or infinity (nothing to divide) gives one card at the minimum.
    /// </summary>
    public static CardGrid Fit(double available, int count, double minWidth = MinWidth, double spacing = 12)
    {
        if (!double.IsFinite(available) || available <= 0) return new CardGrid(1, minWidth);
        var columns = Math.Max(1, (int)Math.Floor((available + spacing) / (minWidth + spacing)));
        if (count > 0 && count < columns)
        {
            var fewest = (int)Math.Ceiling((available + spacing) / (2 * minWidth + spacing));
            columns = Math.Clamp(count, Math.Min(fewest, columns), columns);
        }
        return new CardGrid(columns, (available - spacing * (columns - 1)) / columns);
    }
}
