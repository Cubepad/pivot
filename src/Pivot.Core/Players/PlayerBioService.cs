using System.Collections.Concurrent;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Players;

/// <summary>
/// Player bios, fetched from NBA.com on demand and cached in SQLite for 30 days.
/// Never throws except <see cref="OperationCanceledException"/> when the caller's own token is cancelled:
/// on any other failure it returns the cached bio (even a stale one) or null.
/// </summary>
public sealed class PlayerBioService(INbaStatsClient client, Func<PivotDb> openDb, TimeProvider? time = null)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<int, Lazy<Task<PlayerBio?>>> _inFlight = new();

    public Task<PlayerBio?> GetAsync(int playerId, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled<PlayerBio?>(ct);
        // Only the entry that wins GetOrAdd is ever evaluated, so only one request starts. The shared work
        // ignores caller tokens; each caller just stops waiting on cancellation.
        Lazy<Task<PlayerBio?>>? mine = null;
        mine = new Lazy<Task<PlayerBio?>>(() => Task.Run(() => SharedAsync(playerId, mine!)));
        var entry = _inFlight.GetOrAdd(playerId, mine);
        return entry.Value.WaitAsync(ct);
    }

    private async Task<PlayerBio?> SharedAsync(int playerId, Lazy<Task<PlayerBio?>> entry)
    {
        try { return await RunAsync(playerId).ConfigureAwait(false); }
        finally { _inFlight.TryRemove(KeyValuePair.Create(playerId, entry)); } // only ever our own entry
    }

    private async Task<PlayerBio?> RunAsync(int playerId)
    {
        PlayerBio? cached = null;
        try
        {
            cached = Read(playerId);
            if (cached != null && _time.GetUtcNow() - cached.FetchedAt <= MaxAge) return cached;

            var tables = await client.GetAsync("commonplayerinfo",
                new Dictionary<string, string> { ["LeagueID"] = "00", ["PlayerID"] = playerId.ToString() },
                CancellationToken.None).ConfigureAwait(false);
            var table = tables.FirstOrDefault(t => t.Name == "CommonPlayerInfo");
            var bio = table == null ? null : Mappers.FromCommonPlayerInfo(table, _time.GetUtcNow());
            if (bio == null) return cached;

            try { using var db = openDb(); db.UpsertPlayerBio(bio); }
            catch (Exception) { /* couldn't cache it; the fetched bio is still good */ }
            return bio;
        }
        catch (Exception)
        {
            return cached;
        }
    }

    private PlayerBio? Read(int playerId)
    {
        using var db = openDb();
        return db.GetPlayerBio(playerId);
    }
}
