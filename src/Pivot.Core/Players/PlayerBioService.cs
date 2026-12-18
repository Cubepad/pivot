using System.Collections.Concurrent;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Players;

/// <summary>
/// Player bios, fetched from NBA.com on demand and cached in SQLite for 30 days.
/// Never throws except <see cref="OperationCanceledException"/> when the caller's token is cancelled:
/// on any other failure it returns the cached bio (even a stale one) or null.
/// </summary>
public sealed class PlayerBioService(INbaStatsClient client, Func<PivotDb> openDb, TimeProvider? time = null)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<int, Task<PlayerBio?>> _inFlight = new();

    public Task<PlayerBio?> GetAsync(int playerId, CancellationToken ct) =>
        _inFlight.GetOrAdd(playerId, id => RunAsync(id, ct));

    private async Task<PlayerBio?> RunAsync(int playerId, CancellationToken ct)
    {
        // Yield first so the dictionary entry exists before the finally below can remove it.
        await Task.Yield();
        PlayerBio? cached = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            cached = Read(playerId);
            if (cached != null && _time.GetUtcNow() - cached.FetchedAt <= MaxAge) return cached;

            var tables = await client.GetAsync("commonplayerinfo",
                new Dictionary<string, string> { ["LeagueID"] = "00", ["PlayerID"] = playerId.ToString() }, ct);
            var table = tables.FirstOrDefault(t => t.Name == "CommonPlayerInfo");
            var bio = table == null ? null : Mappers.FromCommonPlayerInfo(table, _time.GetUtcNow());
            if (bio == null) return cached;

            using (var db = openDb()) db.UpsertPlayerBio(bio);
            return bio;
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            return cached;
        }
        finally
        {
            _inFlight.TryRemove(playerId, out _);
        }
    }

    private PlayerBio? Read(int playerId)
    {
        using var db = openDb();
        return db.GetPlayerBio(playerId);
    }
}
