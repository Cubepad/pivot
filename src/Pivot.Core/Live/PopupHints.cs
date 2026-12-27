using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Teams;

namespace Pivot.Core.Live;

/// <summary>Why the score popup mentions another game.</summary>
public enum HintKind
{
    /// <summary>It is going down to the wire.</summary>
    Close,

    /// <summary>The popup's own game is over, and this one is being played.</summary>
    On,

    /// <summary>The popup's own game is over, and this one is still to come today.</summary>
    Next,
}

/// <summary>Another game than the one the score popup shows, worth switching to.</summary>
/// <param name="Teams">"DET 98 – CHI 97", or without points before tip-off.</param>
/// <param name="Status">"Q4 2:10", or when it starts.</param>
public sealed record PopupHint(HintKind Kind, string GameId, string Teams, string Status)
{
    public string Label => Kind switch { HintKind.Close => "Close game", HintKind.On => "On now", _ => "Next" };
}

/// <summary>A game of the day as <see cref="PopupHints"/> looks at it.</summary>
/// <param name="Live">Its live score, if it has one.</param>
/// <param name="TipOff">When it starts, for a game that is still to come.</param>
/// <param name="IsFavourite">One of the user's favourite teams plays.</param>
public sealed record HintGame(ScoreChoice Choice, LiveGame? Live, DateTimeOffset? TipOff, bool IsFavourite);

/// <summary>
/// Which other game the score popup mentions: one that is close near its end, whatever the popup shows, and once the popup's own game
/// is over any game that is on or still to come. The favourites' games go first. A game that is mentioned stays until it no longer
/// qualifies, so that the line doesn't jump between games while somebody reaches for it.
/// </summary>
public sealed class PopupHints
{
    private const int LastMinutes = 5 * 60;
    private const int CloseAt = 5, NoLongerAt = 9; // points; apart, or a game around the limit would come and go with every basket
    private static readonly TimeSpan LateStart = TimeSpan.FromMinutes(30);

    private readonly HashSet<string> _hidden = [];
    private (HintKind Kind, string GameId)? _shown;

    /// <summary>The user doesn't want to hear of this game again.</summary>
    public void Hide(string gameId) => _hidden.Add(gameId);

    /// <summary>What the copy of Pivot that takes the popup over must know to go on the same way.</summary>
    public string State => string.Join(',', new[] { _shown is { } s ? $"{s.Kind}:{s.GameId}" : "" }.Concat(_hidden));

    /// <summary>Goes on from another copy's <see cref="State"/>.</summary>
    public void GoOn(string state)
    {
        var parts = state.Split(',');
        _shown = parts[0].Split(':') is [var kind, var id] && Enum.TryParse<HintKind>(kind, out var k) ? (k, id) : null;
        _hidden.UnionWith(parts.Skip(1).Where(p => p.Length > 0));
    }

    /// <param name="gameId">The popup's own game.</param>
    /// <param name="isOver">That game is over.</param>
    /// <param name="close">Whether to mention close games at all.</param>
    /// <param name="next">Whether to offer another game once the popup's own is over.</param>
    public PopupHint? Look(IReadOnlyList<HintGame> games, string gameId, bool isOver, DateTimeOffset now, bool close = true, bool next = true)
    {
        var others = games.Where(g => g.Choice.GameId != gameId && !_hidden.Contains(g.Choice.GameId)).ToList();
        var found = close ? Pick(HintKind.Close, others.Where(IsClose).OrderByDescending(g => g.IsFavourite).ThenBy(g => Apart(g.Live!))) : null;
        if (isOver && next)
        {
            found ??= Pick(HintKind.On, others.Where(g => g.Live is { IsFinal: false }).OrderByDescending(g => g.IsFavourite).ThenBy(g => Apart(g.Live!)));
            found ??= Pick(HintKind.Next, others.Where(g => g.Live is null && g.TipOff > now - LateStart).OrderByDescending(g => g.IsFavourite).ThenBy(g => g.TipOff));
        }
        _shown = found is null ? null : (found.Kind, found.GameId);
        return found;
    }

    private PopupHint? Pick(HintKind kind, IEnumerable<HintGame> from)
    {
        var list = from.ToList();
        var game = list.FirstOrDefault(g => g.Choice.GameId == _shown?.GameId) ?? list.FirstOrDefault();
        return game is null ? null : new(kind, game.Choice.GameId, game.Choice.Teams, game.Choice.Status);
    }

    private bool IsClose(HintGame g) => g.Live is { IsFinal: false } live && IsLate(live.Text)
        && Apart(live) is var apart && (apart <= CloseAt || apart < NoLongerAt && _shown == (HintKind.Close, g.Choice.GameId));

    private static int Apart(LiveGame live) => Math.Abs(live.AwayPts - live.HomePts);

    /// <summary>In the last five minutes of the fourth quarter, or in overtime, which lasts five. Goes by the texts of <see cref="LiveGame.Text"/>.</summary>
    internal static bool IsLate(string text)
    {
        if (text.StartsWith("End of ", StringComparison.Ordinal)) text = text["End of ".Length..] + " 0:00";
        if (text.StartsWith("OT", StringComparison.Ordinal)) return true;
        return text.StartsWith("Q4 ", StringComparison.Ordinal) && text[3..].Split(':') is [var m, var s]
            && int.TryParse(m, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && minutes * 60 + seconds <= LastMinutes;
    }

    /// <summary>The day's games as they are now.</summary>
    public static IReadOnlyList<HintGame> Games(PivotDb db, IReadOnlyDictionary<string, LiveGame> live, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture)
    {
        var favourites = FavouriteTeams.Load(db);
        return ScorePopups.Day(db, now).Select(g => new HintGame(ScorePopups.Choice(g, live, zone, culture),
            GameStatusText.Played(g) ? null : live.GetValueOrDefault(g.GameId), ScorePopups.IsToCome(g) ? g.StartUtc : null,
            favourites.Contains(g.AwayTeamId) || favourites.Contains(g.HomeTeamId))).ToList();
    }
}
