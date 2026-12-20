using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Nba;
using Pivot.Core.Tests.Fakes;

namespace Pivot.Core.Tests;

public sealed class GameDetailsServiceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-gd-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private readonly FakeStatsClient _client = new();
    private readonly Clock _clock = new();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static NbaApiException Offline() =>
        new("Network error calling playbyplayv3: no route", null, new HttpRequestException("no route"));

    /// <summary>A recognised PlayByPlay table with rows but no scores.</summary>
    private static IReadOnlyList<StatsTable> ScorelessV2() =>
    [
        new StatsTable("PlayByPlay", ["EVENTNUM", "PERIOD", "PCTIMESTRING", "SCORE"],
            [[Json("1"), Json("1"), Json("\"12:00\""), Json("null")]]),
    ];

    private static System.Text.Json.JsonElement Json(string text) =>
        System.Text.Json.JsonDocument.Parse(text).RootElement.Clone();

    public GameDetailsServiceTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = new PivotDb(_cs);
        db.Migrate();
        db.UpsertGames(new[]
        {
            new Game("FINAL", "2023-24", "Regular Season", new DateOnly(2024, 1, 5), 1610612747, 1610612738, 100, 98),
            new Game("LIVE", "2023-24", "Regular Season", new DateOnly(2024, 1, 6), 1610612747, 1610612738, null, null),
        });
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private GameDetailsService Service() => new(_client, () => new PivotDb(_cs), _clock);

    private FakeStatsClient AllV3() => _client
        .MapJson("playbyplayv3", "playbyplayv3.json")
        .MapJson("boxscoretraditionalv3", "boxscoretraditionalv3.json");

    /// <summary>The cached flags, without the timestamp.</summary>
    private GameDetailsState State(string id) { using var db = new PivotDb(_cs); return db.GetDetailsState(id) with { FlowFetchedAt = null }; }

    private void MarkUnavailable(string id, DateTimeOffset at) { using var db = new PivotDb(_cs); db.MarkFlowUnavailable(id, at); }

    [Fact]
    public async Task Final_game_is_fetched_once_then_cached()
    {
        AllV3();
        var first = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.NotNull(first.Flow);
        Assert.NotEmpty(first.Starters);
        Assert.True(first.FromNetwork);
        Assert.False(first.FlowUnavailable);
        Assert.Equal(new GameDetailsState(true, true, false), State("FINAL"));
        var calls = _client.Calls.Count;
        Assert.Equal(2, calls);
        var pbp = _client.Calls.Single(c => c.Endpoint == "playbyplayv3");
        Assert.Equal("FINAL", pbp.Parameters["GameID"]);
        Assert.Equal("0", pbp.Parameters["StartPeriod"]);
        Assert.Equal("0", pbp.Parameters["EndPeriod"]);
        var box = _client.Calls.Single(c => c.Endpoint == "boxscoretraditionalv3");
        Assert.Equal("FINAL", box.Parameters["GameID"]);
        Assert.Equal("0", box.Parameters["RangeType"]);

        var second = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.Equal(calls, _client.Calls.Count);
        Assert.False(second.FromNetwork);
        Assert.Equal(first.Flow!.Points.Count, second.Flow!.Points.Count);
        Assert.Equal(first.Starters.Count, second.Starters.Count);
    }

    [Fact]
    public async Task V3_failure_falls_back_to_v2()
    {
        _client.ThrowWhen = c => c.Endpoint.EndsWith("v3") ? new NbaApiException("v3 down") : null;
        var d = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.NotNull(d.Flow);
        Assert.NotEmpty(d.Starters);
        Assert.True(d.FromNetwork);
        Assert.Contains(_client.Calls, c => c.Endpoint == "playbyplayv2");
        Assert.Contains(_client.Calls, c => c.Endpoint == "boxscoretraditionalv2");
        Assert.Equal(new GameDetailsState(true, true, false), State("FINAL"));
    }

    [Fact]
    public async Task Not_final_game_is_never_cached()
    {
        AllV3();
        var d = await Service().GetAsync("LIVE", CancellationToken.None);
        Assert.NotNull(d.Flow);
        Assert.NotEmpty(d.Starters);
        Assert.Equal(new GameDetailsState(false, false, false), State("LIVE"));
        await Service().GetAsync("LIVE", CancellationToken.None);
        Assert.Equal(2, _client.JsonCallCount("playbyplayv3"));
    }

    [Fact]
    public async Task Genuinely_empty_play_by_play_marks_unavailable_for_final_games()
    {
        AllV3().MapJsonText("playbyplayv3", """{"game":{"actions":[]}}""");
        _client.TablesWhen = c => c.Endpoint == "playbyplayv2" ? ScorelessV2() : null;
        var d = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.Null(d.Flow);
        Assert.True(d.FlowUnavailable);
        Assert.NotEmpty(d.Starters);
        Assert.Equal(new GameDetailsState(true, false, true), State("FINAL"));
        using (var db = new PivotDb(_cs)) Assert.Equal(_clock.Now, db.GetDetailsState("FINAL").FlowFetchedAt);

        var before = _client.Calls.Count;
        var again = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.Equal(before, _client.Calls.Count);
        Assert.True(again.FlowUnavailable);
    }

    [Fact]
    public async Task Unrecognised_responses_never_mark_unavailable()
    {
        AllV3().MapJsonText("playbyplayv3", """{"resource":"playbyplay","parameters":{}}""");
        _client.EmptyWhen = c => c.Endpoint == "playbyplayv2"; // a result set, but no PlayByPlay table
        var d = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.Null(d.Flow);
        Assert.False(d.FlowUnavailable);
        Assert.Contains(_client.Calls, c => c.Endpoint == "playbyplayv2");
        Assert.False(State("FINAL").FlowUnavailable);

        // v2 columns missing is just as unrecognised.
        _client.EmptyWhen = null;
        _client.TablesWhen = c => c.Endpoint == "playbyplayv2"
            ? [new StatsTable("PlayByPlay", ["EVENTNUM", "PERIOD"], [])]
            : null;
        var d2 = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.False(d2.FlowUnavailable);
        Assert.False(State("FINAL").FlowUnavailable);
        Assert.Equal(2, _client.JsonCallCount("playbyplayv3")); // not settled, so asked again
    }

    [Fact]
    public async Task Empty_v3_but_unrecognised_v2_does_not_mark()
    {
        AllV3().MapJsonText("playbyplayv3", """{"game":{"actions":[]}}""");
        _client.EmptyWhen = c => c.Endpoint == "playbyplayv2";
        var d = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.False(d.FlowUnavailable);
        Assert.False(State("FINAL").FlowUnavailable);
    }

    [Fact]
    public async Task Unavailable_mark_older_than_30_days_is_refetched()
    {
        AllV3();
        using (var db = new PivotDb(_cs))
            db.SaveStarters("FINAL", [new StarterInfo(1, 1610612747, true, "G")], _clock.Now);
        MarkUnavailable("FINAL", _clock.Now.AddDays(-31));

        var d = await Service().GetAsync("FINAL", CancellationToken.None);

        Assert.Equal(1, _client.JsonCallCount("playbyplayv3"));
        Assert.NotNull(d.Flow);
        Assert.False(d.FlowUnavailable);
        Assert.True(d.FromNetwork);
        Assert.True(State("FINAL").FlowCached);
    }

    [Fact]
    public async Task Unavailable_mark_younger_than_30_days_is_kept()
    {
        AllV3();
        using (var db = new PivotDb(_cs))
            db.SaveStarters("FINAL", [new StarterInfo(1, 1610612747, true, "G")], _clock.Now);
        MarkUnavailable("FINAL", _clock.Now.AddDays(-29));

        var d = await Service().GetAsync("FINAL", CancellationToken.None);

        Assert.Empty(_client.Calls);
        Assert.Null(d.Flow);
        Assert.True(d.FlowUnavailable);
        Assert.False(d.FromNetwork);
    }

    [Fact]
    public async Task Expired_mark_that_cannot_be_refetched_is_not_shown_as_unavailable()
    {
        AllV3();
        MarkUnavailable("FINAL", _clock.Now.AddDays(-40));
        _client.ThrowWhen = c => c.Endpoint == "playbyplayv3" ? Offline() : null;

        var d = await Service().GetAsync("FINAL", CancellationToken.None);

        Assert.Null(d.Flow);
        Assert.False(d.FlowUnavailable); // offline message, not a stale "not available"
    }

    [Fact]
    public async Task Offline_makes_one_single_attempt_request_and_marks_nothing()
    {
        AllV3();
        _client.ThrowWhen = _ => Offline();

        var d = await Service().GetAsync("FINAL", CancellationToken.None);

        var call = Assert.Single(_client.Calls);
        Assert.Equal("playbyplayv3", call.Endpoint);
        Assert.Equal(1, call.Options?.MaxAttempts);
        Assert.Null(d.Flow);
        Assert.Empty(d.Starters);
        Assert.False(d.FlowUnavailable);
        Assert.False(d.FromNetwork);
        Assert.Equal(new GameDetailsState(false, false, false), State("FINAL"));
    }

    [Fact]
    public async Task Http_error_on_v3_still_tries_v2()
    {
        AllV3();
        _client.ThrowWhen = c => c.Endpoint.EndsWith("v3") ? new NbaApiException($"HTTP 500 from {c.Endpoint}", 500) : null;

        var d = await Service().GetAsync("FINAL", CancellationToken.None);

        Assert.NotNull(d.Flow);
        Assert.NotEmpty(d.Starters);
        Assert.Contains(_client.Calls, c => c.Endpoint == "playbyplayv2");
        Assert.Contains(_client.Calls, c => c.Endpoint == "boxscoretraditionalv2");
        Assert.All(_client.Calls, c => Assert.Equal(1, c.Options?.MaxAttempts));
    }

    [Fact]
    public async Task Box_score_transport_failure_skips_its_v2()
    {
        AllV3();
        using (var db = new PivotDb(_cs))
            db.SaveFlowJson("FINAL", GameFlowJson.Serialize(new GameFlow([new ScorePoint(1, 0, "12:00", 0, 0)], 4)), _clock.Now);
        _client.ThrowWhen = c => c.Endpoint == "boxscoretraditionalv3" ? Offline() : null;

        var d = await Service().GetAsync("FINAL", CancellationToken.None);

        Assert.Equal("boxscoretraditionalv3", Assert.Single(_client.Calls).Endpoint);
        Assert.NotNull(d.Flow);
        Assert.Empty(d.Starters);
    }

    [Fact]
    public async Task Offline_returns_cache_and_never_throws()
    {
        using (var db = new PivotDb(_cs))
            db.SaveStarters("FINAL", [new StarterInfo(1, 1610612747, true, "G")], DateTimeOffset.UtcNow);
        _client.AlwaysThrow = new NbaApiException("offline");
        var d = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.Null(d.Flow);
        Assert.Single(d.Starters);
        Assert.False(d.FromNetwork);
        Assert.False(d.FlowUnavailable);
        Assert.False(State("FINAL").FlowUnavailable); // a network failure is not "unavailable"

        var empty = await Service().GetAsync("LIVE", CancellationToken.None);
        Assert.Null(empty.Flow);
        Assert.Empty(empty.Starters);
    }

    [Fact]
    public async Task Unknown_game_makes_no_request()
    {
        AllV3();
        var d = await Service().GetAsync("nope", CancellationToken.None);
        Assert.Equal(new GameDetails(null, [], false, false).Flow, d.Flow);
        Assert.Empty(d.Starters);
        Assert.False(d.FlowUnavailable);
        Assert.False(d.FromNetwork);
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public async Task Concurrent_calls_share_one_fetch()
    {
        AllV3();
        var gate = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        _client.JsonGate = gate.Task;
        _client.OnCall = _ => started.TrySetResult();
        var svc = Service();
        var a = svc.GetAsync("FINAL", CancellationToken.None);
        await started.Task;
        var b = svc.GetAsync("FINAL", CancellationToken.None);
        gate.SetResult();
        var results = await Task.WhenAll(a, b);
        Assert.All(results, r => Assert.NotNull(r.Flow));
        Assert.Equal(1, _client.JsonCallCount("playbyplayv3"));
        Assert.Equal(1, _client.JsonCallCount("boxscoretraditionalv3"));
    }
}
