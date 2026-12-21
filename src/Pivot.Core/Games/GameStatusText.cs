using System.Globalization;
using Pivot.Core.Data;

namespace Pivot.Core.Games;

/// <summary>Wording for a game that has no score in the database yet.</summary>
public static class GameStatusText
{
    /// <summary>True once both scores are synced: only then are a box score and game flow worth fetching.</summary>
    public static bool Played(GameSummary g) => g.HomePts != null && g.AwayPts != null;

    /// <summary>
    /// "Live", "Final" (final on NBA.com, score not synced yet) or "Postponed" from the league schedule; otherwise the local tip-off
    /// time in the culture's short time pattern, or "Scheduled" without one. A game only ever seen in a game log
    /// (no schedule status) reads "Not final", as before.
    /// </summary>
    public static string Unplayed(GameSummary g, TimeZoneInfo zone, CultureInfo culture) => g.Status switch
    {
        null => "Not final",
        GameStatus.Live => "Live",
        GameStatus.Final => "Final",
        GameStatus.Postponed => "Postponed",
        _ when g.StartUtc is { } start => TimeZoneInfo.ConvertTime(start, zone).ToString("t", culture),
        _ => "Scheduled",
    };
}
