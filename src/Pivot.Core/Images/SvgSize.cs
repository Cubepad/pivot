using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pivot.Core.Images;

/// <summary>The pixel size to draw an SVG at.</summary>
public static partial class SvgSize
{
    /// <summary>The largest size with the SVG's own shape (its viewBox) inside a square; the square itself when it has none.</summary>
    public static (double Width, double Height) Fit(byte[] svg, double square)
    {
        var head = Encoding.UTF8.GetString(svg, 0, Math.Min(svg.Length, 4096));
        var match = ViewBox().Match(head);
        if (!match.Success || !Read(match.Groups[1], out var w) || !Read(match.Groups[2], out var h) || w <= 0 || h <= 0)
            return (square, square);
        return w >= h ? (square, square * h / w) : (square * w / h, square);
    }

    private static bool Read(Group g, out double value) =>
        double.TryParse(g.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    [GeneratedRegex(@"viewBox\s*=\s*[""']\s*[-+.\deE]+[\s,]+[-+.\deE]+[\s,]+([-+.\deE]+)[\s,]+([-+.\deE]+)\s*[""']")]
    private static partial Regex ViewBox();
}
