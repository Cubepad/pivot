using System.Collections.Concurrent;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Games;

/// <param name="FlowUnavailable">NBA.com has no play-by-play for this (final) game.</param>
/// <param name="FromNetwork">Some part of this result was fetched during this call.</param>
public sealed record GameDetails(GameFlow? Flow, IReadOnlyList<StarterInfo> Starters, bool FlowUnavailable, bool FromNetwork);

/// <summary>
/// Starters and play-by-play for a game, fetched when its page opens and kept forever once the game is final.
/// Never throws except <see cref="OperationCanceledException"/> when the caller's own token is cancelled:
/// on any other failure it returns whatever is cached.
/// </summary>
public sealed class GameDetailsService(INbaStatsClient client, Func<PivotDb> openDb, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Lazy<Task<GameDetails>>> _inFlight = new();

    public Task<GameDetails> GetAsync(string gameId, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled<GameDetails>(ct);
        // Only the entry that wins GetOrAdd is evaluated, so one fetch per game. The shared work ignores caller
        // tokens; each caller just stops waiting on cancellation.
        Lazy<Task<GameDetails>>? mine = null;
        mine = new Lazy<Task<GameDetails>>(() => Task.Run(() => SharedAsync(gameId, mine!)));
        var entry = _inFlight.GetOrAdd(gameId, mine);
        return entry.Value.WaitAsync(ct);
    }

    private async Task<GameDetails> SharedAsync(string gameId, Lazy<Task<GameDetails>> entry)
    {
        try { return await RunAsync(gameId).ConfigureAwait(false); }
        finally { _inFlight.TryRemove(KeyValuePair.Create(gameId, entry)); }
    }

    private static GameDetails Empty => new(null, [], false, false);

    private async Task<GameDetails> RunAsync(string gameId)
    {
        GameFlow? flow = null;
        IReadOnlyList<StarterInfo> starters = [];
        var unavailable = false;
        try
        {
            GameSummary? game;
            var state = new GameDetailsState(false, false, false);
            try
            {
                using var db = openDb();
                game = db.GetGame(gameId);
                if (game == null) return Empty;
                state = db.GetDetailsState(gameId);
                if (state.StartersCached) starters = db.GetStarters(gameId);
                if (state.FlowCached) flow = GameFlowJson.Deserialize(db.GetFlowJson(gameId)); // unreadable = not cached
                unavailable = state.FlowUnavailable;
            }
            catch (Exception) { return Empty; }

            var haveStarters = state.StartersCached && starters.Count > 0;
            var flowSettled = flow != null || unavailable;
            if (haveStarters && flowSettled) return new GameDetails(flow, starters, flow == null && unavailable, false);

            var final = game.HomePts != null && game.AwayPts != null;
            var fromNetwork = false;
            var startersTask = haveStarters ? null : FetchStartersAsync(gameId);
            var flowTask = flowSettled ? null : FetchFlowAsync(gameId);

            if (startersTask != null)
            {
                var fetched = await startersTask.ConfigureAwait(false);
                if (fetched.Count > 0)
                {
                    starters = fetched;
                    fromNetwork = true;
                    if (final) Try(db => db.SaveStarters(gameId, fetched, _time.GetUtcNow()));
                }
            }
            if (flowTask != null)
            {
                var (fetched, threw) = await flowTask.ConfigureAwait(false);
                if (fetched != null)
                {
                    flow = fetched;
                    fromNetwork = true;
                    if (final) Try(db => db.SaveFlowJson(gameId, GameFlowJson.Serialize(fetched), _time.GetUtcNow()));
                }
                else if (!threw && final)
                {
                    unavailable = true;
                    Try(db => db.MarkFlowUnavailable(gameId, _time.GetUtcNow()));
                }
            }
            return new GameDetails(flow, starters, flow == null && unavailable, fromNetwork);
        }
        catch (Exception)
        {
            return new GameDetails(flow, starters, flow == null && unavailable, false);
        }
    }

    private void Try(Action<PivotDb> write)
    {
        try { using var db = openDb(); write(db); }
        catch (Exception) { /* couldn't cache it; the fetched data is still good */ }
    }

    private static Dictionary<string, string> PbpParams(string gameId) =>
        new() { ["GameID"] = gameId, ["StartPeriod"] = "0", ["EndPeriod"] = "0" };

    private static Dictionary<string, string> BoxParams(string gameId) =>
        new() { ["GameID"] = gameId, ["StartPeriod"] = "0", ["EndPeriod"] = "0", ["StartRange"] = "0", ["EndRange"] = "0", ["RangeType"] = "0" };

    /// <summary>v3, then v2. Threw is true if any call failed with an exception (so "no data" may just be the network).</summary>
    private async Task<(GameFlow? Flow, bool Threw)> FetchFlowAsync(string gameId)
    {
        var threw = false;
        try
        {
            var json = await client.GetJsonAsync("playbyplayv3", PbpParams(gameId), CancellationToken.None).ConfigureAwait(false);
            var flow = GameFlowParsing.FromV3(json);
            if (flow != null) return (flow, threw);
        }
        catch (Exception) { threw = true; }
        try
        {
            var tables = await client.GetAsync("playbyplayv2", PbpParams(gameId), CancellationToken.None).ConfigureAwait(false);
            var table = tables.FirstOrDefault(t => t.Name == "PlayByPlay");
            return (table == null ? null : GameFlowParsing.FromV2(table), threw);
        }
        catch (Exception) { return (null, true); }
    }

    private async Task<IReadOnlyList<StarterInfo>> FetchStartersAsync(string gameId)
    {
        try
        {
            var json = await client.GetJsonAsync("boxscoretraditionalv3", BoxParams(gameId), CancellationToken.None).ConfigureAwait(false);
            var list = GameFlowParsing.StartersFromV3(json);
            if (list.Count > 0) return list;
        }
        catch (Exception) { }
        try
        {
            var tables = await client.GetAsync("boxscoretraditionalv2", BoxParams(gameId), CancellationToken.None).ConfigureAwait(false);
            var table = tables.FirstOrDefault(t => t.Name == "PlayerStats");
            return table == null ? [] : GameFlowParsing.StartersFromV2(table);
        }
        catch (Exception) { return []; }
    }
}
