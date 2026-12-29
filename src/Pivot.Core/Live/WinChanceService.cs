using System.Collections.Concurrent;
using Pivot.Core.Data;
using Pivot.Core.Games;

namespace Pivot.Core.Live;

/// <summary>What is stored of a game's win chances. Without <paramref name="Swing"/>, ESPN had none when it was asked.</summary>
public sealed record StoredChances(DateTimeOffset FetchedAt, double? Swing, WinChances? Chances);

/// <summary>
/// The win chances of finished games, from ESPN: one request for a day's games, then one for each game, once. One instance: the pages
/// share its requests. Nothing but the date and ESPN's id of the game is sent, and nothing here throws.
/// </summary>
/// <param name="enabled">Whether ESPN may be asked. What is stored shows either way.</param>
public sealed class WinChanceService(Func<DateOnly, CancellationToken, Task<IReadOnlyList<ScoreboardGame>>> scoreboard,
    Func<string, CancellationToken, Task<LiveBox?>> summary, Func<PivotDb> openDb, Func<bool> enabled, TimeProvider? time = null)
{
    /// <summary>ESPN has win chances for every game from here on.</summary>
    public const string FirstSeason = "2017-18";

    /// <summary>How long "ESPN has none" is believed of an old game, and of one from the last days.</summary>
    private static readonly TimeSpan OldFor = TimeSpan.FromDays(30), NewFor = TimeSpan.FromHours(1);
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);
    private const int AtOnce = 3;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Lazy<Task<WinChances?>>> _inFlight = new();
    private readonly ConcurrentDictionary<DateOnly, Lazy<Task<IReadOnlyList<ScoreboardGame>>>> _days = new();
    private DateTimeOffset _notBefore;

    public static bool Has(string season) => string.CompareOrdinal(season, FirstSeason) >= 0;

    /// <summary>Null when there are none, or they couldn't be fetched.</summary>
    public Task<WinChances?> GetAsync(string gameId)
    {
        Lazy<Task<WinChances?>>? mine = null;
        mine = new(() => Task.Run(async () =>
        {
            try { return await RunAsync(gameId).ConfigureAwait(false); }
            catch (Exception)
            {
                _notBefore = _time.GetUtcNow() + Pause; // out of reach, or asking for fewer requests
                return null;
            }
            finally { _inFlight.TryRemove(KeyValuePair.Create(gameId, mine!)); }
        }));
        return _inFlight.GetOrAdd(gameId, mine).Value;
    }

    /// <summary>The swings of the games that have one, fetching those that are missing a few at a time.</summary>
    public async Task<IReadOnlyDictionary<string, double>> SwingsAsync(IReadOnlyList<string> gameIds, CancellationToken ct)
    {
        var found = new ConcurrentDictionary<string, double>();
        await Parallel.ForEachAsync(gameIds, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = ct }, async (id, token) =>
        {
            if (await GetAsync(id).WaitAsync(token).ConfigureAwait(false) is { } chances) found[id] = chances.Swing;
        }).ConfigureAwait(false);
        return found;
    }

    private async Task<WinChances?> RunAsync(string gameId)
    {
        GameSummary game;
        var now = _time.GetUtcNow();
        using (var db = openDb())
        {
            if (db.GetWinChances(gameId) is { } stored)
            {
                if (stored.Chances is not null) return stored.Chances;
                var recent = db.GetGame(gameId) is { } g && now - new DateTimeOffset(g.Date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) < TimeSpan.FromDays(3);
                if (stored.Swing is null && now - stored.FetchedAt < (recent ? NewFor : OldFor)) return null;
            }
            if (!enabled() || now < _notBefore || db.GetGame(gameId) is not { HomePts: not null, AwayPts: not null } played || !Has(played.Season)) return null;
            game = played;
        }
        WinChances? chances = null;
        if (await EventAsync(game).ConfigureAwait(false) is { } e && await summary(e.EventId, CancellationToken.None).ConfigureAwait(false) is { Chances: { } all })
            chances = e.HomeTeamId == game.HomeTeamId ? all : all.Swapped(); // the two sources can disagree on a neutral court
        try { using var db = openDb(); db.SaveWinChances(gameId, chances, now); }
        catch (Exception) { /* couldn't keep it; what was fetched is still good */ }
        return chances;
    }

    private async Task<ScoreboardGame?> EventAsync(GameSummary game)
    {
        var day = _days.GetOrAdd(game.Date, d => new(() => scoreboard(d, CancellationToken.None)));
        IReadOnlyList<ScoreboardGame> games;
        try { games = await day.Value.ConfigureAwait(false); }
        catch (Exception)
        {
            _days.TryRemove(KeyValuePair.Create(game.Date, day));
            throw;
        }
        var found = games.FirstOrDefault(g => g.IsFinal && g.EventId.Length > 0
            && (g.HomeTeamId == game.HomeTeamId && g.AwayTeamId == game.AwayTeamId || g.HomeTeamId == game.AwayTeamId && g.AwayTeamId == game.HomeTeamId));
        // A day asked about before its games were over is asked about again.
        if (found is null) _days.TryRemove(KeyValuePair.Create(game.Date, day));
        return found;
    }
}
