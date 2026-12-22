using Pivot.Core.Teams;

namespace Pivot.Core.Scores;

/// <summary>
/// The score's colours: a smooth run from red through orange, yellow and a little green to dark blue for 1 to 9.9, a
/// blue-to-purple blend for a 10 and deep purple for 10+.
/// </summary>
public static class ScoreColors
{
    private static readonly (double At, Rgb Color)[] Stops = new (double, string)[]
    {
        (1, "B0201C"), (3, "D63A26"), (4.5, "EA6A24"), (5.4, "F0A52E"), (6, "E8CB3E"), (6.6, "6CB866"), (7.2, "1B78B5"), (8.2, "1F5CC4"), (9.9, "123A9C"),
    }.Select(s => (s.Item1, Rgb.Parse(s.Item2))).ToArray();

    public static Rgb TenStart { get; } = Rgb.Parse("1B3FA8");
    public static Rgb TenEnd { get; } = Rgb.Parse("6B3CC0");
    public static Rgb Legendary { get; } = Rgb.Parse("4A148C");
    /// <summary>The thin line round a 10+.</summary>
    public static Rgb LegendaryEdge { get; } = Rgb.Parse("B79AF0");

    private static readonly Rgb Dark = Rgb.Parse("000000");
    private static readonly Rgb Light = Rgb.Parse("FFFFFF");

    /// <summary>The colour behind a score below 10.</summary>
    public static Rgb Fill(double score)
    {
        var v = Math.Clamp(PerformanceScore.Rounded(score), Stops[0].At, Stops[^1].At);
        var i = 1;
        while (i < Stops.Length - 1 && Stops[i].At < v) i++;
        var ((a, from), (b, to)) = (Stops[i - 1], Stops[i]);
        return Mix(from, to, (v - a) / (b - a));
    }

    /// <summary>Black or white, whichever is easier to read on <paramref name="fill"/>.</summary>
    public static Rgb TextOn(Rgb fill) => Contrast(fill, Dark) >= Contrast(fill, Light) ? Dark : Light;

    public static double Contrast(Rgb a, Rgb b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(Rgb c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

    // Mixed in Oklab, where halfway between two colours looks halfway, so no stretch turns muddy.
    private static Rgb Mix(Rgb a, Rgb b, double t)
    {
        var (p, q) = (ToLab(a), ToLab(b));
        return FromLab(p.L + (q.L - p.L) * t, p.A + (q.A - p.A) * t, p.B + (q.B - p.B) * t);
    }

    private static double Linear(byte c) => c / 255.0 is var x && x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);

    private static byte Byte(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return (byte)Math.Round(255 * (x <= 0.0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055));
    }

    private static (double L, double A, double B) ToLab(Rgb c)
    {
        var (r, g, b) = (Linear(c.R), Linear(c.G), Linear(c.B));
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s, 1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s,
            0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s);
    }

    private static Rgb FromLab(double lightness, double a, double b)
    {
        var l = Math.Pow(lightness + 0.3963377774 * a + 0.2158037573 * b, 3);
        var m = Math.Pow(lightness - 0.1055613458 * a - 0.0638541728 * b, 3);
        var s = Math.Pow(lightness - 0.0894841775 * a - 1.291485548 * b, 3);
        return new Rgb(Byte(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s), Byte(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s),
            Byte(-0.0041960863 * l - 0.7034186147 * m + 1.707614701 * s));
    }
}
