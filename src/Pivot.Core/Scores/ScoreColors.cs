using Pivot.Core.Teams;

namespace Pivot.Core.Scores;

/// <summary>How one score is painted: opaque colours for the box, its thin edge and the number.</summary>
public readonly record struct ScoreLook(Rgb Fill, Rgb Edge, Rgb Text);

/// <summary>
/// The score's colours: red through orange, yellow and a little green to dark blue for 1 to 9.9, a blue-to-purple blend for
/// a 10 and deep purple for 10+. An ordinary game gets a soft tint with the number in the same colour; from 7.2 to 8 the
/// colour fills in, so the better the game, the more it stands out.
/// </summary>
public static class ScoreColors
{
    private static readonly (double At, Rgb Color)[] Stops = new (double, string)[]
    {
        (1, "E5484D"), (4, "EF5B45"), (5, "F58A3A"), (6, "F0C23C"), (6.9, "6CC36A"), (7.4, "2E9BE6"), (8, "2968E0"), (9.9, "1D3FA6"),
    }.Select(s => (s.Item1, Rgb.Parse(s.Item2))).ToArray();

    public static Rgb TenStart { get; } = Rgb.Parse("1D3FA6");
    public static Rgb TenEnd { get; } = Rgb.Parse("7B3FD0");
    public static Rgb Legendary { get; } = Rgb.Parse("4A148C");
    /// <summary>The thin line round a 10 and a 10+.</summary>
    public static Rgb TenEdge { get; } = Rgb.Parse("8C7BEA");
    public static Rgb LegendaryEdge { get; } = Rgb.Parse("B79AF0");

    private static readonly Rgb Black = Rgb.Parse("000000");
    private static readonly Rgb White = Rgb.Parse("FFFFFF");
    private static readonly Rgb DarkBase = Rgb.Parse("22242B");

    /// <summary>The scale's pure colour for a score below 10.</summary>
    public static Rgb Hue(double score)
    {
        var v = Math.Clamp(PerformanceScore.Rounded(score), Stops[0].At, Stops[^1].At);
        var i = 1;
        while (i < Stops.Length - 1 && Stops[i].At < v) i++;
        var ((a, from), (b, to)) = (Stops[i - 1], Stops[i]);
        return Mix(from, to, (v - a) / (b - a));
    }

    /// <summary>The colours of a score below 10 in the light or dark theme. The number always reads at 4.5:1 or better.</summary>
    public static ScoreLook Look(double score, bool dark)
    {
        var hue = Hue(score);
        var full = Math.Clamp((PerformanceScore.Rounded(score) - 7.2) / (8.0 - 7.2), 0, 1);
        var tint = dark ? 0.26 : 0.2;
        var ground = dark ? DarkBase : White;
        var fill = Mix(ground, hue, tint + (1 - tint) * full);
        var edge = Mix(ground, dark ? Mix(hue, White, 0.25 * full) : hue, dark ? 0.6 : 0.65);
        if (full >= 1) edge = Mix(hue, White, 0.25);
        // The number's own colour, moved towards white (or black) until it reads.
        var end = Contrast(fill, White) >= 4.5 ? White : Contrast(fill, Black) >= Contrast(fill, White) ? Black : White;
        var text = hue;
        for (var t = dark ? 0.3 : 0.2; t <= 1.001 && Contrast(fill, text) < 5.5; t += 0.1) text = Mix(hue, end, Math.Min(1, t));
        return new ScoreLook(fill, edge, text);
    }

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
