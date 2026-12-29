using Pivot.Core.Games;

namespace Pivot.Core.Charts;

/// <summary>
/// Pixel geometry for a game-flow chart in a width × height box.
/// <paramref name="Steps"/> is a step line: (x0,y0),(x1,y0),(x1,y1),(x2,y1)… ending at (width, y_last), or where the game has got to.
/// </summary>
public sealed record FlowGeometry(
    IReadOnlyList<(double X, double Y)> Steps,
    double ZeroY,
    IReadOnlyList<(double X, string Label)> PeriodMarks,
    double MaxAbsMargin);

/// <summary>Game-flow chart geometry. Margin = home − away; home is drawn above zero.</summary>
public static class FlowLayout
{
    public const int ScaleStep = 5;

    /// <summary>Seconds in a game of <paramref name="periods"/> periods (720 s each quarter, 300 s each overtime).</summary>
    public static int TotalSeconds(int periods)
    {
        var total = 0;
        for (var p = 1; p <= periods; p++) total += Clock.PeriodLength(p);
        return total;
    }

    /// <summary>Largest absolute value rounded up to a multiple of 5, at least 5.</summary>
    public static double Scale(IEnumerable<double> margins)
    {
        var max = 0.0;
        foreach (var m in margins) max = Math.Max(max, Math.Abs(m));
        return Math.Max(ScaleStep, Math.Ceiling(max / ScaleStep) * ScaleStep);
    }

    public static FlowGeometry Build(GameFlow flow, double width, double height)
    {
        var pts = flow.Points;
        var total = TotalSeconds(flow.Periods);
        var zeroY = height / 2;
        var scale = Scale(pts.Select(p => (double)(p.Home - p.Away)));

        double X(int elapsed) => total <= 0 ? 0 : Math.Clamp((double)elapsed / total, 0, 1) * width;
        double Y(int margin) => zeroY - margin / scale * (height / 2);

        var steps = new List<(double X, double Y)>(pts.Count * 2);
        var end = flow.Until is { } until ? X(until) : width;
        for (var i = 0; i < pts.Count; i++)
        {
            var y = Y(pts[i].Home - pts[i].Away);
            steps.Add((X(pts[i].Elapsed), y));
            steps.Add((i + 1 < pts.Count ? X(pts[i + 1].Elapsed) : end, y));
        }

        var marks = new List<(double X, string Label)>(flow.Periods);
        var start = 0;
        for (var p = 1; p <= flow.Periods; p++)
        {
            marks.Add((X(start), Clock.PeriodLabel(p)));
            start += Clock.PeriodLength(p);
        }

        return new FlowGeometry(steps, zeroY, marks, scale);
    }

    /// <summary>
    /// The same chart for the chance of winning: the home team's certain win is the top edge, the away team's the bottom one, and
    /// the middle is an even chance. <see cref="FlowGeometry.MaxAbsMargin"/> is in percent.
    /// </summary>
    public static FlowGeometry Build(WinChances chances, int periods, int? until, double width, double height)
    {
        var total = TotalSeconds(periods);
        double X(int elapsed) => total <= 0 ? 0 : Math.Clamp((double)elapsed / total, 0, 1) * width;
        var steps = new List<(double X, double Y)>();
        for (var i = 0; i < chances.Points.Count; i++)
        {
            var p = chances.Points[i];
            var y = (1 - p.Home) * height;
            steps.Add((i == 0 ? 0 : X(p.Elapsed), y));
            steps.Add((i + 1 < chances.Points.Count ? X(chances.Points[i + 1].Elapsed) : until is { } end ? X(end) : width, y));
        }
        var marks = new List<(double X, string Label)>(periods);
        for (int p = 1, start = 0; p <= periods; start += Clock.PeriodLength(p++)) marks.Add((X(start), Clock.PeriodLabel(p)));
        return new FlowGeometry(steps, height / 2, marks, 100);
    }

    /// <summary>
    /// The index of the last point at or before the pointer, clamped to the points; -1 when there are none.
    /// </summary>
    public static int Nearest(GameFlow flow, double x, double width)
    {
        var pts = flow.Points;
        if (pts.Count == 0) return -1;
        var t = width <= 0 ? 0 : x / width * TotalSeconds(flow.Periods);
        var idx = 0;
        while (idx + 1 < pts.Count && pts[idx + 1].Elapsed <= t) idx++;
        return idx;
    }
}
