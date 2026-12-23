using System.Collections.Concurrent;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Awards;

/// <summary>
/// Players' awards and the draft, from NBA.com. Awards come one player a request, so a player who is opened or searched for is
/// asked about at once and everyone else in the background. Never throws except when the caller's own token is cancelled.
/// </summary>
public sealed class AwardsService(INbaStatsClient client, Func<PivotDb> openDb, Func<DateOnly> today, TimeProvider? time = null,
    TimeSpan? pause = null)
{
    private static readonly TimeSpan ActiveAge = TimeSpan.FromDays(7), RetiredAge = TimeSpan.FromDays(365), DraftAge = TimeSpan.FromDays(7);
    private const string DraftType = "Draft";
    private const int MaxFailures = 3;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TimeSpan _pause = pause ?? TimeSpan.FromMilliseconds(300); // leaves room for what someone is waiting for
    private readonly ConcurrentDictionary<int, Lazy<Task<bool>>> _inFlight = new();
    private int _running;

    /// <summary>Makes sure the player's awards are stored and recent. True when they are there, even if they couldn't be renewed.</summary>
    public async Task<bool> EnsureAsync(int playerId, CancellationToken ct)
    {
        try
        {
            DateTimeOffset? at;
            Player? player;
            using (var db = openDb())
            {
                player = db.GetPlayer(playerId);
                at = db.AwardsCheckedAt(playerId);
            }
            if (player is null) return false;
            if (at is { } known && _time.GetUtcNow() - known < (IsActive(player) ? ActiveAge : RetiredAge)) return true;
            var fetched = await FetchAsync(playerId, RequestOptions.OnDemand).WaitAsync(ct).ConfigureAwait(false);
            return fetched || at is not null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return false; }
    }

    /// <summary>The draft, then every player who is due. Stops when NBA.com can't be reached; the next run goes on from there.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        try
        {
            await SyncDraftAsync(ct).ConfigureAwait(false);
            IReadOnlyList<int> due;
            var now = _time.GetUtcNow();
            using (var db = openDb()) due = db.GetPlayersDueAwards(ActiveYear, now - ActiveAge, now - RetiredAge);
            var failures = 0;
            foreach (var id in due)
            {
                ct.ThrowIfCancellationRequested();
                failures = await FetchAsync(id, RequestOptions.Default).WaitAsync(ct).ConfigureAwait(false) ? 0 : failures + 1;
                if (failures >= MaxFailures) return;
                await Task.Delay(_pause, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { /* the next run tries again */ }
        finally { Volatile.Write(ref _running, 0); }
    }

    // Awards for a season are given out until June, when its number is still the current one.
    private int ActiveYear => Seasons.StartYear(Seasons.Current(today())) - 1;

    private bool IsActive(Player player) => player.ToYear >= ActiveYear;

    private async Task SyncDraftAsync(CancellationToken ct)
    {
        var season = Seasons.Current(today());
        var now = _time.GetUtcNow();
        using var db = openDb();
        if (db.GetSyncState(season, DraftType)?.CompletedAt is { } at && now - at < DraftAge) return;
        try
        {
            var tables = await client.GetAsync("drafthistory", new Dictionary<string, string>
            {
                ["College"] = "", ["LeagueID"] = "00", ["OverallPick"] = "", ["RoundNum"] = "", ["RoundPick"] = "", ["Season"] = "", ["TeamID"] = "0", ["TopX"] = "",
            }, ct).ConfigureAwait(false);
            var picks = tables.Count == 0 ? [] : Mappers.FromDraftHistory(tables[0]);
            if (picks.Count == 0) return; // an empty answer must never wipe the stored draft
            db.InTransaction(d =>
            {
                d.ReplaceDraft(picks);
                d.SetSyncState(new SeasonSyncState(season, DraftType, now, null));
                return 0;
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { /* the stored draft still stands */ }
    }

    // The shared request ignores the callers' tokens; each caller just stops waiting.
    private Task<bool> FetchAsync(int playerId, RequestOptions options)
    {
        Lazy<Task<bool>>? mine = null;
        mine = new Lazy<Task<bool>>(() => Task.Run(async () =>
        {
            try
            {
                var tables = await client.GetAsync("playerawards", new Dictionary<string, string> { ["PlayerID"] = playerId.ToString() }, CancellationToken.None, options).ConfigureAwait(false);
                if (tables.FirstOrDefault(t => t.Name == "PlayerAwards") is not { } table) return false;
                using var db = openDb();
                db.ReplaceAwards(playerId, Mappers.FromPlayerAwards(table, playerId), _time.GetUtcNow());
                return true;
            }
            catch (Exception) { return false; }
            finally { _inFlight.TryRemove(KeyValuePair.Create(playerId, mine!)); }
        }));
        return _inFlight.GetOrAdd(playerId, mine).Value;
    }
}
