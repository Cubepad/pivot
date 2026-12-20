using Pivot.Core.Charts;
using Pivot.Core.Games;

namespace Pivot.Core.Tests;

public class FlowLayoutTests
{
    private static GameFlow Flow(int periods, params (int Period, int Elapsed, int H, int A)[] pts)
    {
        var list = new List<ScorePoint> { new(1, 0, "12:00", 0, 0) };
        list.AddRange(pts.Select(p => new ScorePoint(p.Period, p.Elapsed, "0:00", p.H, p.A)));
        return new GameFlow(list, periods);
    }

    [Fact]
    public void Steps_hold_margin_until_next_score()
    {
        // Total 2880 s, width 2880 → 1 px per second. Margins 0, +2, -1; max 2 → scale 5; half-height 50 → 10 px per point.
        var g = FlowLayout.Build(Flow(4, (1, 720, 2, 0), (2, 1440, 2, 3)), 2880, 100);
        Assert.Equal(50, g.ZeroY);
        Assert.Equal(5, g.MaxAbsMargin);
        Assert.Equal(new (double, double)[]
        {
            (0, 50), (720, 50),      // 0–0 holds until the first score
            (720, 30), (1440, 30),   // +2 holds until the next score
            (1440, 60), (2880, 60),  // -1 holds to the end of the game
        }, g.Steps);
    }

    [Fact]
    public void Scale_rounds_up_to_multiple_of_five()
    {
        Assert.Equal(15, FlowLayout.Build(Flow(4, (1, 10, 11, 0)), 100, 100).MaxAbsMargin);
        Assert.Equal(15, FlowLayout.Build(Flow(4, (1, 10, 0, 15)), 100, 100).MaxAbsMargin);
        Assert.Equal(20, FlowLayout.Build(Flow(4, (1, 10, 16, 0), (1, 20, 16, 30)), 100, 100).MaxAbsMargin);
        Assert.Equal(5, FlowLayout.Build(Flow(4), 100, 100).MaxAbsMargin);

        var g = FlowLayout.Build(Flow(4, (1, 10, 0, 15)), 100, 100);
        Assert.Equal(100, g.Steps[^1].Y); // -15 of ±15 sits on the bottom edge
    }

    [Fact]
    public void Overtime_widens_the_game_and_adds_marks()
    {
        // Two overtimes: 2880 + 300 + 300 = 3480 s.
        var g = FlowLayout.Build(Flow(6, (5, 2880 + 150, 1, 0)), 3480, 100);
        Assert.Equal(new[] { "Q1", "Q2", "Q3", "Q4", "OT1", "OT2" }, g.PeriodMarks.Select(m => m.Label));
        Assert.Equal(new double[] { 0, 720, 1440, 2160, 2880, 3180 }, g.PeriodMarks.Select(m => m.X));
        Assert.Equal(3030, g.Steps[1].X); // the OT1 score lands half way through OT1
        Assert.Equal(3480, g.Steps[^1].X);
    }

    [Fact]
    public void Nearest_point_at_or_before_pointer()
    {
        var flow = Flow(4, (1, 720, 2, 0), (2, 1440, 2, 3));
        Assert.Equal(0, FlowLayout.Nearest(flow, 0, 2880));
        Assert.Equal(0, FlowLayout.Nearest(flow, 719, 2880));
        Assert.Equal(1, FlowLayout.Nearest(flow, 720, 2880));
        Assert.Equal(1, FlowLayout.Nearest(flow, 1439, 2880));
        Assert.Equal(2, FlowLayout.Nearest(flow, 2000, 2880));
        Assert.Equal(0, FlowLayout.Nearest(flow, -50, 2880));
        Assert.Equal(2, FlowLayout.Nearest(flow, 5000, 2880));
    }
}
