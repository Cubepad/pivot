using Pivot.Core.Data;

namespace Pivot.Core.ViewModels;

/// <summary>
/// Which games and performances are saved. One instance for the app, used on the UI thread, so every button for the same
/// thing agrees. The database is written first: a failed write throws and changes nothing here.
/// </summary>
public sealed class SavedMarks(Func<PivotDb> openDb, Func<DateTimeOffset>? now = null)
{
    private readonly Func<DateTimeOffset> _now = now ?? (() => DateTimeOffset.UtcNow);
    private HashSet<string>? _games;
    private HashSet<(string GameId, int PlayerId)>? _performances;

    /// <summary>Raised after a game or performance is saved or removed.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the game is saved, or with a player that player's performance in it.</summary>
    public bool IsSaved(string gameId, int playerId = 0)
    {
        Load();
        return playerId == 0 ? _games!.Contains(gameId) : _performances!.Contains((gameId, playerId));
    }

    /// <summary>Saves or removes the game (<paramref name="playerId"/> 0) or the player's performance in it.</summary>
    public void Set(string gameId, int playerId, bool saved)
    {
        if (gameId.Length == 0) return;
        Load();
        using (var db = openDb())
        {
            if (playerId == 0) db.SetGameSaved(gameId, saved, _now());
            else db.SetPerformanceSaved(gameId, playerId, saved, _now());
        }
        if (playerId == 0) { if (saved) _games!.Add(gameId); else _games!.Remove(gameId); }
        else if (saved) _performances!.Add((gameId, playerId));
        else _performances!.Remove((gameId, playerId));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Load()
    {
        if (_games != null && _performances != null) return;
        using var db = openDb();
        var games = db.GetSavedGames().ToHashSet();
        _performances = db.GetSavedPerformances().ToHashSet();
        _games = games;
    }
}
