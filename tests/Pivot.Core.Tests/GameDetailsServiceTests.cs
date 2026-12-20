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

    private GameDetailsService Service() => new(_client, () => new PivotDb(_cs));

    private FakeStatsClient AllV3() => _client
        .MapJson("playbyplayv3", "playbyplayv3.json")
        .MapJson("boxscoretraditionalv3", "boxscoretraditionalv3.json");

    private GameDetailsState State(string id) { using var db = new PivotDb(_cs); return db.GetDetailsState(id); }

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
    public async Task Empty_play_by_play_marks_unavailable_for_final_games()
    {
        AllV3().MapJsonText("playbyplayv3", """{"game":{"actions":[]}}""");
        _client.EmptyWhen = c => c.Endpoint == "playbyplayv2";
        var d = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.Null(d.Flow);
        Assert.True(d.FlowUnavailable);
        Assert.NotEmpty(d.Starters);
        Assert.Equal(new GameDetailsState(true, false, true), State("FINAL"));

        var before = _client.Calls.Count;
        var again = await Service().GetAsync("FINAL", CancellationToken.None);
        Assert.Equal(before, _client.Calls.Count);
        Assert.True(again.FlowUnavailable);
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
