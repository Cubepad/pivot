namespace Pivot.Core.Charts;

/// <summary>Chart geometry, kept out of the control so it can be tested.</summary>
public static class ChartLayout
{
    /// <summary>
    /// Rounds a data range out to a "nice" axis: a step of 1, 2 or 5 × 10ⁿ (at least <paramref name="minStep"/>),
    /// the smallest one that needs no more than <paramref name="maxTicks"/> intervals.
    /// </summary>
    public static (double Min, double Max, IReadOnlyList<double> Ticks) NiceAxis(
        double min, double max, int maxTicks, double minStep = 0)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max))
            throw new ArgumentException("Axis range must be finite.");
        if (min > max) (min, max) = (max, min);
        if (min == max) { min -= 1; max += 1; }
        if (maxTicks < 2) maxTicks = 2;

        var step = ChooseStep(min, max, maxTicks, minStep);
        var lo = Math.Floor(min / step) * step;
        var hi = Math.Ceiling(max / step) * step;
        var count = (int)Math.Round((hi - lo) / step);
        var ticks = new List<double>(count + 1);
        for (var i = 0; i <= count; i++)
            ticks.Add(Math.Round(lo + i * step, 10));
        return (ticks[0], ticks[^1], ticks);
    }

    private static double ChooseStep(double min, double max, int maxTicks, double minStep)
    {
        var exponent = (int)Math.Floor(Math.Log10((max - min) / maxTicks)) - 1;
        double[] multipliers = { 1, 2, 5 };
        while (true)
        {
            foreach (var m in multipliers)
            {
                var step = m * Math.Pow(10, exponent);
                if (step < minStep) continue;
                var intervals = Math.Ceiling(max / step) - Math.Floor(min / step);
                if (intervals <= maxTicks) return step;
            }
            exponent++;
        }
    }

    /// <summary>Maps data points into a width × height box: x grows right, y is flipped so larger values sit higher.</summary>
    public static IReadOnlyList<(double X, double Y)> ToPixels(
        IReadOnlyList<(double X, double Y)> points,
        double xMin, double xMax, double yMin, double yMax, double width, double height)
    {
        var result = new List<(double X, double Y)>(points.Count);
        foreach (var (x, y) in points)
        {
            var px = xMax == xMin ? width / 2 : (x - xMin) / (xMax - xMin) * width;
            var py = yMax == yMin ? height / 2 : height - (y - yMin) / (yMax - yMin) * height;
            result.Add((px, py));
        }
        return result;
    }
}
