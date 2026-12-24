namespace Pivot.Core.Layout;

/// <summary>A window's place on the screen, in pixels.</summary>
public readonly record struct Place(int X, int Y, int Width, int Height)
{
    public bool Overlaps(Place o) => X < o.X + o.Width && o.X < X + Width && Y < o.Y + o.Height && o.Y < Y + Height;
}

/// <summary>Where the next mini player opens: the bottom right corner, or the first free place to the left of it.</summary>
public static class MiniPlaces
{
    /// <param name="area">The screen without the taskbar.</param>
    /// <param name="taken">The mini players that are open.</param>
    /// <param name="step">How far up and left each one goes when there is no free place, so that every title bar shows.</param>
    public static Place Next(Place area, int width, int height, int gap, int step, IReadOnlyCollection<Place> taken)
    {
        (width, height) = (Math.Min(width, area.Width), Math.Min(height, area.Height));
        var (right, bottom) = (area.X + area.Width, area.Y + area.Height);
        Place At(int x, int y) => new(Math.Clamp(x, area.X, right - width), Math.Clamp(y, area.Y, bottom - height), width, height);
        for (var x = right - gap - width; x >= area.X; x -= width + gap)
            if (At(x, bottom - gap - height) is var free && !taken.Any(free.Overlaps)) return free;
        var back = step * (taken.Count % 8);
        return At(right - gap - width - back, bottom - gap - height - back);
    }
}
