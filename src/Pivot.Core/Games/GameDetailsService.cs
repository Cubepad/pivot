using System.Collections.Concurrent;
using Pivot.Core.Data;
using Pivot.Core.Nba;

namespace Pivot.Core.Games;

/// <param name="FlowUnavailable">NBA.com has no play-by-play for this (final) game.</param>
/// <param name="FromNetwork">Some part of this result was fetched during this call.</param>
public sealed record GameDetails(GameFlow? Flow, IReadOnlyList<StarterInfo> Starters, bool FlowUnavailable, bool FromNetwork);

/// <param name="Plays">In game order; null when they couldn't be fetched.</param>
/// <param name="Offline">NBA.com couldn't be reached.</param>
public sealed record GamePlays(IReadOnlyList<GamePlay>? Plays, bool Offline = false);

/// <summary>
/// Starters and play-by-play for a game, fetched when its page opens and kept forever once the game is final
/// (a "no play-by-play" mark is trusted for <see cref="UnavailableFor"/>, then asked again).
/// Each request is a single attempt (<see cref="RequestOptions.OnDemand"/>) and a connection failure stops the rest,
/// so offline reaches the page's connection message quickly.
/// Never throws except <see cref="OperationCanceledException"/> when the caller's own token is cancelled:
/// on any other failure it returns whatever is cached.
/// </summary>
public sealed class GameDetailsService(INbaStatsClient client, Func<PivotDb> openDb, TimeProvider? time = null)
{
    /// <summary>How long "NBA.com has no play-by-play for this game" is believed before asking again.</summary>
    public static readonly TimeSpan UnavailableFor = TimeSpan.FromDays(30);

    /// <summary>True while a "no play-by-play" mark in <paramref name="state"/> is still believed (it expires after <see cref="UnavailableFor"/>).</summary>
    public static bool IsUnavailable(GameDetailsState state, DateTimeOffset nowUtc) =>
        state.FlowUnavailable && state.FlowFetchedAt is { } at && nowUtc - at < UnavailableFor;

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

    /// <summary>
    /// A final game's plays. <see cref="GetAsync"/> stores them with the flow, so call it first; a game whose flow was stored before
    /// Pivot kept plays is asked for once more. Never throws.
    /// </summary>
    public Task<GamePlays> GetPlaysAsync(string gameId) => Task.Run(async () =>
    {
        try
        {
            using (var db = openDb())
            {
                if (db.GetPlays(gameId) is { } stored) return new GamePlays(stored);
                if (db.GetGame(gameId) is not { HomePts: not null, AwayPts: not null } game || !Seasons.HasPlayByPlay(game.Season)) return new GamePlays([]);
            }
            var json = await client.GetJsonAsync("playbyplayv3", PbpParams(gameId), CancellationToken.None, RequestOptions.OnDemand).ConfigureAwait(false);
            var plays = PlayParsing.FromV3(json);
            if (plays is { Count: > 0 }) Try(db => db.SavePlays(gameId, plays, _time.GetUtcNow()));
            return new GamePlays(plays);
        }
        catch (Exception ex) { return new GamePlays(null, Unreachable(ex)); }
    });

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
                if (!Seasons.HasPlayByPlay(game.Season)) return new GameDetails(null, [], true, false); // nobody recorded any
                state = db.GetDetailsState(gameId);
                if (state.StartersCached) starters = db.GetStarters(gameId);
                if (state.FlowCached) flow = GameFlowJson.Deserialize(db.GetFlowJson(gameId)); // unreadable = not cached
                unavailable = IsUnavailable(state, _time.GetUtcNow());
            }
            catch (Exception) { return Empty; }

            var haveStarters = state.StartersCached && starters.Count > 0;
            var flowSettled = flow != null || unavailable;
            if (haveStarters && flowSettled) return new GameDetails(flow, starters, flow == null && unavailable, false);

            var final = game.HomePts != null && game.AwayPts != null;
            var fromNetwork = false;
            var offline = false;

            // Play-by-play first: if NBA.com can't be reached, don't spend more requests on the box score.
            if (!flowSettled)
            {
                var (fetched, plays, settled, unreachable) = await FetchFlowAsync(gameId).ConfigureAwait(false);
                offline = unreachable;
                if (fetched != null)
                {
                    flow = fetched;
                    fromNetwork = true;
                    if (final) Try(db => db.SaveFlowJson(gameId, GameFlowJson.Serialize(fetched), _time.GetUtcNow()));
                    if (final && plays is { Count: > 0 }) Try(db => db.SavePlays(gameId, plays, _time.GetUtcNow()));
                }
                else if (settled && final)
                {
                    unavailable = true;
                    Try(db => db.MarkFlowUnavailable(gameId, _time.GetUtcNow()));
                }
            }
            if (!haveStarters && !offline)
            {
                var fetched = await FetchStartersAsync(gameId).ConfigureAwait(false);
                if (fetched.Count > 0)
                {
                    starters = fetched;
                    fromNetwork = true;
                    if (final) Try(db => db.SaveStarters(gameId, fetched, _time.GetUtcNow()));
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

    private static bool Unreachable(Exception ex) => ex is NbaApiException { IsConnectionFailure: true };

    /// <summary>
    /// v3, then v2. <c>Empty</c> is true only when every response was a recognised shape with no scores, which is the
    /// one case that says NBA.com has no play-by-play; a failure or an odd response says nothing. <c>Offline</c> means
    /// v3 could not reach NBA.com, so v2 was not tried. HTTP errors and odd v3 responses still fall back to v2.
    /// </summary>
    private async Task<(GameFlow? Flow, IReadOnlyList<GamePlay>? Plays, bool Empty, bool Offline)> FetchFlowAsync(string gameId)
    {
        var known = true;
        try
        {
            var json = await client.GetJsonAsync("playbyplayv3", PbpParams(gameId), CancellationToken.None, RequestOptions.OnDemand)
                .ConfigureAwait(false);
            if (GameFlowParsing.TryFromV3(json, out var flow))
            {
                if (flow != null) return (flow, PlayParsing.FromV3(json), false, false);
            }
            else known = false;
        }
        catch (Exception ex) when (Unreachable(ex)) { return (null, null, false, true); }
        catch (Exception) { known = false; }
        try
        {
            var tables = await client.GetAsync("playbyplayv2", PbpParams(gameId), CancellationToken.None, RequestOptions.OnDemand)
                .ConfigureAwait(false);
            var recognised = GameFlowParsing.TryFromV2(tables.FirstOrDefault(t => t.Name == "PlayByPlay"), out var flow);
            if (flow != null) return (flow, null, false, false);
            return (null, null, known && recognised, false);
        }
        catch (Exception) { return (null, null, false, false); }
    }

    private async Task<IReadOnlyList<StarterInfo>> FetchStartersAsync(string gameId)
    {
        try
        {
            var json = await client.GetJsonAsync("boxscoretraditionalv3", BoxParams(gameId), CancellationToken.None, RequestOptions.OnDemand)
                .ConfigureAwait(false);
            var list = GameFlowParsing.StartersFromV3(json);
            if (list.Count > 0) return list;
        }
        catch (Exception ex) when (Unreachable(ex)) { return []; }
        catch (Exception) { }
        try
        {
            var tables = await client.GetAsync("boxscoretraditionalv2", BoxParams(gameId), CancellationToken.None, RequestOptions.OnDemand)
                .ConfigureAwait(false);
            var table = tables.FirstOrDefault(t => t.Name == "PlayerStats");
            return table == null ? [] : GameFlowParsing.StartersFromV2(table);
        }
        catch (Exception) { return []; }
    }
}
