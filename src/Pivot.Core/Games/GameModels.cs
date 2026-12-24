namespace Pivot.Core.Games;

/// <summary>The score at one moment: a new point is recorded each time the score changes.</summary>
/// <param name="Clock">Game clock remaining in the period, e.g. "7:42".</param>
public sealed record ScorePoint(int Period, int Elapsed, string Clock, int Home, int Away);

/// <summary>Score changes over a game. <c>Points[0]</c> is 0–0 at Elapsed 0.</summary>
/// <param name="Until">How many seconds of a game that is on have been played; null once it is over.</param>
public sealed record GameFlow(IReadOnlyList<ScorePoint> Points, int Periods, int? Until = null);

/// <summary>Game clock rules: periods 1–4 last 720 s, each overtime 300 s.</summary>
public static class Clock
{
    public static int PeriodLength(int period) => period <= 4 ? 720 : 300;

    /// <summary>Seconds elapsed in the game: all earlier periods plus the part of this one already played.</summary>
    public static int Elapsed(int period, int secondsRemaining)
    {
        var before = 0;
        for (var p = 1; p < period; p++) before += PeriodLength(p);
        return before + PeriodLength(period) - secondsRemaining;
    }

    public static string PeriodLabel(int period) => period <= 4 ? $"Q{period}" : $"OT{period - 4}";

    public static string Format(int secondsRemaining) =>
        $"{secondsRemaining / 60}:{secondsRemaining % 60:00}";
}
