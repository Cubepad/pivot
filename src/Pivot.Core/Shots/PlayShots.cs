using Pivot.Core.Games;

namespace Pivot.Core.Shots;

/// <summary>Finds the shot of a play on the game's chart. NBA.com and ESPN list the two apart, without an id they share.</summary>
public static class PlayShots
{
    /// <summary>The plays and the chart may round the clock differently.</summary>
    private const int Apart = 2;

    /// <summary>Whether the play is a field goal try, which a chart has. Free throws aren't on it.</summary>
    public static bool IsShot(GamePlay play) => play.Players.Count > 0 && !play.Text.Contains("free throw", StringComparison.OrdinalIgnoreCase)
        && (play.Text.Contains(" makes ", StringComparison.Ordinal) || play.Text.Contains(" misses ", StringComparison.Ordinal)
            || play.Text.Contains(" blocks ", StringComparison.Ordinal)); // ESPN's way of writing a blocked shot

    /// <summary>The play's shot; null when the chart doesn't have it.</summary>
    /// <param name="plays">All of the game's: a player can miss twice in the same second.</param>
    public static Shot? Find(IEnumerable<Shot> shots, IEnumerable<GamePlay> plays, GamePlay play)
    {
        if (!IsShot(play)) return null;
        var near = shots.Where(s => s.Period == play.Period && s.Made == play.Scored && Math.Abs(s.Clock - play.Remaining) <= Apart && play.Players.Contains(s.PlayerId))
            .GroupBy(s => (Off: Math.Abs(s.Clock - play.Remaining), Other: s.PlayerId != play.Players[0])).MinBy(g => g.Key)?.ToList();
        if (near is null) return null;
        var before = plays.TakeWhile(p => !ReferenceEquals(p, play)).Count(p => p.Period == play.Period && p.Remaining == play.Remaining
            && p.Scored == play.Scored && IsShot(p) && p.Players[0] == play.Players[0]);
        return near[Math.Min(before, near.Count - 1)];
    }
}
