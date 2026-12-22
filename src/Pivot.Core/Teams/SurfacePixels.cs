namespace Pivot.Core.Teams;

/// <summary>
/// Draws a <see cref="SurfaceSpec"/> into opaque pixels: the gradient, its tint and a fine grain, already blended. The
/// grain is what keeps the slow gradient from showing bands, so no live blur effect is needed on top.
/// </summary>
public static class SurfacePixels
{
    /// <summary>
    /// The most a pixel's channels move from the exact gradient, in 0-255 steps, before rounding. Half a step is just
    /// enough: every pixel is one of the two nearest colours, in the right share, so there are no bands and no visible grain.
    /// </summary>
    public const double Grain = 0.5;

    /// <summary>BGRA pixels, row by row from the top-left, 4 bytes each, fully opaque. The same input gives the same pixels.</summary>
    public static byte[] Render(SurfaceSpec spec, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var pixels = new byte[width * height * 4];
        var random = 0x9E3779B9u;
        var i = 0;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var across = (x + 0.5) / width;
                var (r, g, b) = At(spec, spec.Diagonal ? (across + (y + 0.5) / height) / 2 : across);
                // xorshift: one value per pixel, the same for every channel, so the grain has no colour of its own.
                random ^= random << 13;
                random ^= random >> 17;
                random ^= random << 5;
                var grain = (random / (double)uint.MaxValue * 2 - 1) * Grain;
                pixels[i++] = ToByte(b + grain);
                pixels[i++] = ToByte(g + grain);
                pixels[i++] = ToByte(r + grain);
                pixels[i++] = 255;
            }
        return pixels;
    }

    /// <summary>The blended colour at <paramref name="offset"/> along the gradient, unrounded.</summary>
    internal static (double R, double G, double B) At(SurfaceSpec spec, double offset)
    {
        var stops = spec.Stops;
        var next = 0;
        while (next < stops.Count && stops[next].Offset < offset) next++;
        var a = stops[Math.Max(next - 1, 0)];
        var b = stops[Math.Min(next, stops.Count - 1)];
        var t = b.Offset > a.Offset ? (offset - a.Offset) / (b.Offset - a.Offset) : 0;
        var alpha = (a.Alpha + (b.Alpha - a.Alpha) * t) * (1 - spec.TintOpacity);
        return (Mix(a.Color.R, b.Color.R, spec.Tint.R), Mix(a.Color.G, b.Color.G, spec.Tint.G), Mix(a.Color.B, b.Color.B, spec.Tint.B));

        double Mix(byte from, byte to, byte under) => (from + (to - from) * t) * alpha + under * (1 - alpha);
    }

    static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
}
