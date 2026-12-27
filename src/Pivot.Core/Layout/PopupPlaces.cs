using System.Globalization;

namespace Pivot.Core.Layout;

/// <summary>
/// Where the score popup was left: as shares of the room it can move in (0 is the left or top edge, 1 the right or bottom one), so
/// that a corner stays a corner on a screen of another size or scaling, and a point on the screen it was on.
/// </summary>
public readonly record struct PopupSpot(double Across, double Down, int ScreenX, int ScreenY)
{
    public static PopupSpot Of(Place area, Place window) => new(
        Share(window.X - area.X, area.Width - window.Width), Share(window.Y - area.Y, area.Height - window.Height),
        area.X + area.Width / 2, area.Y + area.Height / 2);

    /// <summary>The same spot on this screen, wholly on it.</summary>
    public Place On(Place area, int width, int height)
    {
        (width, height) = (Math.Min(width, area.Width), Math.Min(height, area.Height));
        return new(area.X + (int)Math.Round(Across * (area.Width - width)), area.Y + (int)Math.Round(Down * (area.Height - height)), width, height);
    }

    /// <summary>As it is stored; <see cref="Parse"/> reads it.</summary>
    public string Text => string.Create(CultureInfo.InvariantCulture, $"{Across:0.####} {Down:0.####} {ScreenX} {ScreenY}");

    public static PopupSpot? Parse(string? text) =>
        text?.Split(' ') is [var a, var d, var x, var y]
        && double.TryParse(a, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var across) && across is >= 0 and <= 1
        && double.TryParse(d, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var down) && down is >= 0 and <= 1
        && int.TryParse(x, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var screenX)
        && int.TryParse(y, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var screenY)
            ? new PopupSpot(across, down, screenX, screenY) : null;

    private static double Share(int from, int room) => room <= 0 ? 0 : Math.Clamp((double)from / room, 0, 1);
}

/// <summary>The fixed places the score popup can open at.</summary>
public static class PopupPlaces
{
    /// <summary>The choice of opening where it was left.</summary>
    public const string Last = "Last";

    public const string BottomRight = "BottomRight";

    /// <summary>Every choice, the default first.</summary>
    public static readonly IReadOnlyList<string> All = [Last, BottomRight, "BottomCentre", "BottomLeft", "TopRight", "TopCentre", "TopLeft"];

    /// <summary>The place on this screen, or the nearest one along the same edge that is free. With none free, the place itself.</summary>
    /// <param name="area">The screen without the taskbar.</param>
    /// <param name="taken">The other small windows that are open.</param>
    public static Place Next(string place, Place area, int width, int height, int gap, IReadOnlyCollection<Place> taken)
    {
        (width, height) = (Math.Min(width, area.Width), Math.Min(height, area.Height));
        var (left, right) = (area.X + gap, area.X + area.Width - gap - width);
        var y = Math.Clamp(place.StartsWith("Top", StringComparison.Ordinal) ? area.Y + gap : area.Y + area.Height - gap - height, area.Y, area.Y + area.Height - height);
        var x = place.EndsWith("Left", StringComparison.Ordinal) ? left : place.EndsWith("Centre", StringComparison.Ordinal) ? area.X + (area.Width - width) / 2 : right;
        var wanted = new Place(Math.Clamp(x, area.X, area.X + area.Width - width), y, width, height);
        return new[] { Free(-1), Free(1) }.OfType<Place>().OrderBy(p => Math.Abs(p.X - wanted.X)).Cast<Place?>().FirstOrDefault() ?? wanted;

        // Past each window in the way, one after another, until there is room or the screen ends.
        Place? Free(int direction)
        {
            var at = wanted;
            while (taken.Where(at.Overlaps).Cast<Place?>().FirstOrDefault() is { } other)
            {
                at = at with { X = direction < 0 ? other.X - gap - width : other.X + other.Width + gap };
                if (at.X < area.X || at.X + width > area.X + area.Width) return null;
            }
            return at;
        }
    }
}
