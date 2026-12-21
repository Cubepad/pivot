namespace Pivot.Core.Layout;

/// <summary>
/// The hover preview's growth: how much, how soon, how fast, and from which point a card grows so it stays inside its
/// grid's sides and bottom.
/// </summary>
public static class CardGrowth
{
    public const double Scale = 1.25;
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// The render-transform origin (0–1 on each axis) for a card at (<paramref name="left"/>, <paramref name="top"/>)
    /// in a grid of the given size. It is the centre, moved just enough that the grown card stays within the grid's left,
    /// right and bottom edges; the top doesn't bind. When the grown card is wider than the grid, it grows from the centre.
    /// A width or height of 0 or less gives the centre.
    /// </summary>
    public static (double X, double Y) Origin(double left, double top, double width, double height,
        double gridWidth, double gridHeight, double scale = Scale)
    {
        var e = scale - 1;
        if (width <= 0 || height <= 0 || e <= 0) return (0.5, 0.5);

        // The origin fraction x pushes the card's left edge out by x·width·e and its right edge by (1 − x)·width·e.
        var lo = 1 - (gridWidth - left - width) / (width * e);
        var hi = left / (width * e);
        var x = lo > hi ? 0.5 : Math.Clamp(Math.Clamp(0.5, lo, hi), 0, 1);

        var bottom = 1 - (gridHeight - top - height) / (height * e);
        var y = Math.Clamp(Math.Max(0.5, bottom), 0, 1);
        return (x, y);
    }
}
