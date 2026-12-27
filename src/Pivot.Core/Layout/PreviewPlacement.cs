namespace Pivot.Core.Layout;

public readonly record struct LayoutRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>Where a game card's hover preview opens, and when. All values are in the window's effective pixels.</summary>
public static class PreviewPlacement
{
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(480);
    public static readonly TimeSpan CloseDuration = TimeSpan.FromMilliseconds(380);

    public const double WidthFactor = 2;
    /// <summary>Room for both top scorers side by side with a long name, the stats and the score.</summary>
    public const double MinWidth = 640;
    public const double MaxWidth = 860;
    /// <summary>Room kept between the panel and the window's edges.</summary>
    public const double Margin = 12;

    /// <summary>The panel's width: about twice the card's, never wider than the window.</summary>
    public static double Width(double cardWidth, double windowWidth) =>
        Math.Max(0, Math.Min(Math.Clamp(cardWidth * WidthFactor, MinWidth, MaxWidth), windowWidth - 2 * Margin));

    /// <summary>
    /// The panel centred over the card, then moved just enough to stay inside the window below
    /// <paramref name="top"/> (the title bar). A panel taller than the window is cut to it.
    /// </summary>
    public static LayoutRect Fit(LayoutRect card, double panelHeight, double windowWidth, double windowHeight, double top = 0)
    {
        var width = Width(card.Width, windowWidth);
        var height = Math.Max(0, Math.Min(panelHeight, windowHeight - top - 2 * Margin));
        return new LayoutRect(
            Within(card.X + (card.Width - width) / 2, Margin, windowWidth - Margin - width),
            Within(card.Y + (card.Height - height) / 2, top + Margin, windowHeight - Margin - height),
            width, height);
    }

    private static double Within(double value, double min, double max) => Math.Max(min, Math.Min(value, max));
}
