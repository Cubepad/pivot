namespace Pivot.Core.Layout;

public readonly record struct ItemSize(double Width, double Height);

public readonly record struct ItemPosition(double X, double Y);

/// <summary>Where each item goes, and the size of the whole flow.</summary>
public sealed record WrapPlacement(IReadOnlyList<ItemPosition> Positions, double Width, double Height);

/// <summary>Lays items out left to right, starting a new line when the next one would pass the available width.</summary>
public static class WrapLayout
{
    /// <summary>
    /// Items sit <paramref name="spacing"/> apart on a line and lines <paramref name="lineSpacing"/> apart; a line is as
    /// tall as its tallest item, and items are top-aligned in it. An item wider than <paramref name="available"/> gets a
    /// line of its own. An infinite width keeps every item on one line.
    /// </summary>
    public static WrapPlacement Place(IReadOnlyList<ItemSize> sizes, double available, double spacing, double lineSpacing)
    {
        var positions = new List<ItemPosition>(sizes.Count);
        double x = 0, y = 0, lineHeight = 0, width = 0;
        foreach (var size in sizes)
        {
            if (x > 0 && x + size.Width > available)
            {
                y += lineHeight + lineSpacing;
                x = 0;
                lineHeight = 0;
            }
            positions.Add(new ItemPosition(x, y));
            width = Math.Max(width, x + size.Width);
            lineHeight = Math.Max(lineHeight, size.Height);
            x += size.Width + spacing;
        }
        return new WrapPlacement(positions, width, sizes.Count == 0 ? 0 : y + lineHeight);
    }
}
