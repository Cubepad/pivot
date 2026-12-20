using Pivot.Core.Games;

namespace Pivot.Core.Tests;

public class GameAnalysisTests
{
    private static ScorePoint P(int period, int elapsed, int h, int a) =>
        new(period, elapsed, "0:00", h, a);

    private static GameFlow Flow(int periods, params (int Period, int Elapsed, int H, int A)[] pts)
    {
        var list = new List<ScorePoint> { P(1, 0, 0, 0) };
        list.AddRange(pts.Select(p => P(p.Period, p.Elapsed, p.H, p.A)));
        return new GameFlow(list, periods);
    }

    [Fact]
    public void Largest_leads_per_team()
    {
        var s = GameAnalysis.Summarize(Flow(4, (1, 10, 5, 0), (1, 20, 5, 8), (1, 30, 12, 8), (1, 40, 12, 15)));
        Assert.Equal(5, s.LargestHomeLead);
        Assert.Equal(3, s.LargestAwayLead);
    }

    [Fact]
    public void Lead_changes_count_through_ties()
    {
        var s = GameAnalysis.Summarize(Flow(4, (1, 10, 2, 0), (1, 20, 2, 2), (1, 30, 2, 4)));
        Assert.Equal(1, s.LeadChanges);
        Assert.Equal(1, s.TimesTied);
    }

    [Fact]
    public void Opening_zero_zero_is_not_a_tie()
    {
        var s = GameAnalysis.Summarize(Flow(4, (1, 10, 2, 0)));
        Assert.Equal(0, s.TimesTied);
        Assert.Equal(0, s.LeadChanges);
    }

    [Fact]
    public void Run_of_ten_detected_and_ended_by_opponent_score()
    {
        var s = GameAnalysis.Summarize(Flow(4,
            (1, 10, 0, 2), (1, 20, 3, 2), (1, 30, 5, 2), (1, 40, 8, 2), (1, 50, 10, 2),
            (1, 60, 12, 2), (1, 70, 12, 4)));
        var run = Assert.Single(s.Runs);
        Assert.True(run.Home);
        Assert.Equal(12, run.Points);
        Assert.Equal(1, run.StartIndex);
        Assert.Equal(6, run.EndIndex);
    }

    [Fact]
    public void Nine_point_spurt_is_not_a_run()
    {
        var s = GameAnalysis.Summarize(Flow(4, (1, 10, 3, 0), (1, 20, 6, 0), (1, 30, 9, 0), (1, 40, 9, 2)));
        Assert.Empty(s.Runs);
    }

    [Fact]
    public void Away_run_and_score_decrease_ends_run()
    {
        var s = GameAnalysis.Summarize(Flow(4, (1, 10, 0, 6), (1, 20, 0, 4), (1, 30, 0, 10)));
        Assert.Empty(s.Runs); // 6, then correction to 4 ends it, then 6 more
        var s2 = GameAnalysis.Summarize(Flow(4, (1, 10, 0, 6), (1, 20, 0, 12)));
        var run = Assert.Single(s2.Runs);
        Assert.False(run.Home);
        Assert.Equal(12, run.Points);
    }

    [Fact]
    public void Line_score_per_period_includes_overtime()
    {
        var s = GameAnalysis.Summarize(Flow(5,
            (1, 100, 10, 8), (2, 800, 25, 20), (3, 1500, 40, 30), (4, 2200, 60, 55),
            (5, 2900, 66, 66)));
        Assert.Equal(new[] { "Q1", "Q2", "Q3", "Q4", "OT1" }, s.LineScore.PeriodLabels);
        Assert.Equal(new[] { 10, 15, 15, 20, 6 }, s.LineScore.Home);
        Assert.Equal(new[] { 8, 12, 10, 25, 11 }, s.LineScore.Away);
    }

    [Fact]
    public void Line_score_period_without_points_is_zero()
    {
        var s = GameAnalysis.Summarize(Flow(2, (1, 100, 2, 0), (2, 800, 4, 0)));
        var s2 = GameAnalysis.Summarize(new GameFlow(new[] { P(1, 0, 0, 0), P(2, 800, 3, 1) }, 2));
        Assert.Equal(new[] { 0, 3 }, s2.LineScore.Home);
        Assert.Equal(new[] { 2, 2 }, s.LineScore.Home);
    }

    [Fact]
    public void Single_point_flow_does_not_throw()
    {
        var s = GameAnalysis.Summarize(new GameFlow(new[] { P(1, 0, 0, 0) }, 4));
        Assert.Equal(0, s.LeadChanges);
        Assert.Equal(4, GameAnalysis.Sparkline(new GameFlow(new[] { P(1, 0, 0, 0) }, 4), 4).Count);
    }

    [Fact]
    public void Sparkline_has_requested_buckets_and_ends_at_final_margin()
    {
        var flow = Flow(4, (1, 100, 2, 0), (2, 1000, 2, 5), (4, 2800, 9, 5));
        var sp = GameAnalysis.Sparkline(flow, 4);
        Assert.Equal(4, sp.Count);
        Assert.Equal(0.25, sp[0].X);
        Assert.Equal(1.0, sp[3].X);
        Assert.Equal(2, sp[0].Margin);   // total 2880, bucket end 720 -> after (1,100)
        Assert.Equal(-3, sp[1].Margin);  // 1440 -> after (2,1000)
        Assert.Equal(4, sp[3].Margin);
        Assert.Throws<ArgumentOutOfRangeException>(() => GameAnalysis.Sparkline(flow, 0));
    }
}
