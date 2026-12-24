namespace Pivot.Core.Games;

/// <summary>A stretch of unanswered scoring. Indexes point into <see cref="GameFlow.Points"/>.</summary>
/// <param name="StartIndex">The point before the run's first score.</param>
/// <param name="EndIndex">The run's last scoring point.</param>
public sealed record Run(bool Home, int Points, int StartIndex, int EndIndex);

/// <summary>Points scored in each period (totals are left to the view).</summary>
public sealed record LineScore(IReadOnlyList<string> PeriodLabels, IReadOnlyList<int> Home, IReadOnlyList<int> Away);

/// <summary>One sparkline sample: X in 0..1 across the game, Margin = home − away at that moment.</summary>
public readonly record struct SparkPoint(double X, double Margin);

public sealed record FlowSummary(
    int LargestHomeLead, int LargestAwayLead, int LeadChanges, int TimesTied,
    IReadOnlyList<Run> Runs, LineScore LineScore);

public static class GameAnalysis
{
    public const int MinRunPoints = 10;

    public static FlowSummary Summarize(GameFlow flow)
    {
        var pts = flow.Points;
        var maxMargin = 0;
        var minMargin = 0;
        var leadChanges = 0;
        var timesTied = 0;
        var lastLeader = 0; // last non-zero sign of the margin

        for (var i = 0; i < pts.Count; i++)
        {
            var m = pts[i].Home - pts[i].Away;
            maxMargin = Math.Max(maxMargin, m);
            minMargin = Math.Min(minMargin, m);
            var sign = Math.Sign(m);
            if (sign != 0)
            {
                if (lastLeader != 0 && sign != lastLeader) leadChanges++;
                lastLeader = sign;
            }
            else if (i > 0 && pts[i - 1].Home != pts[i - 1].Away)
            {
                timesTied++;
            }
        }

        return new FlowSummary(maxMargin, -minMargin, leadChanges, timesTied, FindRuns(pts), BuildLineScore(flow));
    }

    private static List<Run> FindRuns(IReadOnlyList<ScorePoint> pts)
    {
        var runs = new List<Run>();
        bool? runHome = null; // null = no current run; otherwise which team
        var start = 0;
        var gained = 0;

        void Close(int endIndex)
        {
            if (runHome is { } h && gained >= MinRunPoints) runs.Add(new Run(h, gained, start, endIndex));
            runHome = null;
            gained = 0;
        }

        for (var i = 1; i < pts.Count; i++)
        {
            var dh = pts[i].Home - pts[i - 1].Home;
            var da = pts[i].Away - pts[i - 1].Away;
            bool? home = dh > 0 && da == 0 ? true : da > 0 && dh == 0 ? false : null;

            if (home is null) { Close(i - 1); continue; }

            if (runHome is { } cur && cur != home) Close(i - 1);
            if (runHome is null) { runHome = home; start = i - 1; }
            gained += home.Value ? dh : da;
            if (i == pts.Count - 1) Close(i);
        }
        return runs;
    }

    private static LineScore BuildLineScore(GameFlow flow)
    {
        var labels = new List<string>();
        var home = new List<int>();
        var away = new List<int>();
        var prevH = 0;
        var prevA = 0;
        var idx = 0;
        var pts = flow.Points;
        for (var p = 1; p <= flow.Periods; p++)
        {
            // A game that is on has no scores yet for periods to come.
            if (p > 1 && flow.Until is { } until && until <= Clock.Elapsed(p, Clock.PeriodLength(p))) break;
            // Points are in time order: advance to the last point of period p.
            var h = prevH;
            var a = prevA;
            while (idx < pts.Count && pts[idx].Period <= p)
            {
                h = pts[idx].Home;
                a = pts[idx].Away;
                idx++;
            }
            labels.Add(Clock.PeriodLabel(p));
            home.Add(h - prevH);
            away.Add(a - prevA);
            prevH = h;
            prevA = a;
        }
        return new LineScore(labels, home, away);
    }

    public static IReadOnlyList<SparkPoint> Sparkline(GameFlow flow, int buckets)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(buckets, 1);
        var pts = flow.Points;
        var total = 0;
        for (var p = 1; p <= flow.Periods; p++) total += Clock.PeriodLength(p);

        var result = new List<SparkPoint>(buckets);
        var idx = 0; // index of the last point with Elapsed <= threshold
        for (var i = 1; i <= buckets; i++)
        {
            var x = (double)i / buckets;
            if (i == buckets)
            {
                idx = pts.Count - 1;
            }
            else
            {
                var threshold = x * total;
                while (idx + 1 < pts.Count && pts[idx + 1].Elapsed <= threshold) idx++;
            }
            result.Add(new SparkPoint(x, pts.Count == 0 ? 0 : pts[idx].Home - pts[idx].Away));
        }
        return result;
    }
}
