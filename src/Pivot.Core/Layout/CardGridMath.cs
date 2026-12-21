namespace Pivot.Core.Layout;

/// <summary>How many card columns fit, and how wide each card is.</summary>
public readonly record struct CardGrid(int Columns, double CardWidth);

/// <summary>Column maths for a left-aligned grid of cards that fills the available width.</summary>
public static class CardGridMath
{
    /// <summary>
    /// Columns = max(1, floor((available + spacing) / (minWidth + spacing))); card width =
    /// min(maxWidth, (available − spacing·(columns − 1)) / columns). A width of 0 or less, NaN or infinity (nothing to
    /// divide) gives one card at <paramref name="minWidth"/>.
    /// </summary>
    public static CardGrid Fit(double available, double minWidth = 320, double maxWidth = 440, double spacing = 12)
    {
        if (!double.IsFinite(available) || available <= 0) return new CardGrid(1, minWidth);
        var columns = Math.Max(1, (int)Math.Floor((available + spacing) / (minWidth + spacing)));
        var width = Math.Min(maxWidth, (available - spacing * (columns - 1)) / columns);
        return new CardGrid(columns, width);
    }
}
