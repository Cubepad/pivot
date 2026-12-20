using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.Players;
using Pivot.Core.Tests.Fakes;

namespace Pivot.Core.Tests;

public sealed class PlayerBioServiceTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-bio-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private readonly FakeStatsClient _client = new();
    private readonly Clock _clock = new();

    public PlayerBioServiceTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = new PivotDb(_cs);
        db.Migrate();
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    private PlayerBioService Service(INbaStatsClient? client = null) => new(client ?? _client, () => new PivotDb(_cs), _clock);

    private void Seed(DateTimeOffset fetchedAt)
    {
        using var db = new PivotDb(_cs);
        db.UpsertPlayerBio(new PlayerBio(2544, new DateOnly(1984, 12, 30), "Old", "6-9", "250", "", "USA", 2003, 1, 1, fetchedAt));
    }

    [Fact]
    public async Task Fresh_cache_makes_no_request()
    {
        Seed(_clock.Now.AddDays(-30));
        var bio = await Service().GetAsync(2544, CancellationToken.None);
        Assert.Equal("Old", bio!.Position);
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public async Task Missing_bio_is_fetched_and_stored()
    {
        var bio = await Service().GetAsync(2544, CancellationToken.None);
        Assert.Equal("Forward", bio!.Position);
        var call = Assert.Single(_client.Calls);
        Assert.Equal("commonplayerinfo", call.Endpoint);
        Assert.Equal("00", call.Parameters["LeagueID"]);
        Assert.Equal("2544", call.Parameters["PlayerID"]);
        using var db = new PivotDb(_cs);
        Assert.Equal(_clock.Now, db.GetPlayerBio(2544)!.FetchedAt);
    }

    [Fact]
    public async Task Stale_cache_refetches()
    {
        Seed(_clock.Now.AddDays(-31));
        var bio = await Service().GetAsync(2544, CancellationToken.None);
        Assert.Equal("Forward", bio!.Position);
        Assert.Single(_client.Calls);
        using var db = new PivotDb(_cs);
        Assert.Equal("Forward", db.GetPlayerBio(2544)!.Position);
    }

    [Fact]
    public async Task Offline_returns_stale_cache()
    {
        Seed(_clock.Now.AddDays(-90));
        _client.AlwaysThrow = new NbaApiException("offline");
        var bio = await Service().GetAsync(2544, CancellationToken.None);
        Assert.Equal("Old", bio!.Position);
    }

    [Fact]
    public async Task Offline_without_cache_returns_null()
    {
        _client.AlwaysThrow = new HttpRequestException("offline");
        Assert.Null(await Service().GetAsync(2544, CancellationToken.None));
    }

    [Fact]
    public async Task Empty_response_returns_stale_cache_or_null()
    {
        _client.EmptyWhen = _ => true;
        Assert.Null(await Service().GetAsync(2544, CancellationToken.None));
        Seed(_clock.Now.AddDays(-90));
        Assert.Equal("Old", (await Service().GetAsync(2544, CancellationToken.None))!.Position);
    }

    [Fact]
    public async Task Failure_does_not_stick_and_later_call_retries()
    {
        var service = Service();
        _client.AlwaysThrow = new NbaApiException("offline");
        Assert.Null(await service.GetAsync(2544, CancellationToken.None));
        _client.AlwaysThrow = null;
        Assert.Equal("Forward", (await service.GetAsync(2544, CancellationToken.None))!.Position);
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GetAsync(2544, cts.Token));
    }

    private sealed class GatedClient : INbaStatsClient
    {
        public readonly TaskCompletionSource Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public async Task<IReadOnlyList<StatsTable>> GetAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct,
            Pivot.Core.Nba.RequestOptions? options = null)
        {
            Interlocked.Increment(ref Calls);
            await Gate.Task;
            return [FakeStatsClient.Load("commonplayerinfo.json")];
        }

        public Task<System.Text.Json.JsonElement> GetJsonAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct,
            Pivot.Core.Nba.RequestOptions? options = null)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task Concurrent_calls_share_one_request()
    {
        var gated = new GatedClient();
        var service = Service(gated);
        var a = service.GetAsync(2544, CancellationToken.None);
        var b = service.GetAsync(2544, CancellationToken.None);
        gated.Gate.SetResult();
        var results = await Task.WhenAll(a, b);
        Assert.Equal(1, gated.Calls);
        Assert.All(results, r => Assert.Equal(2544, r!.PlayerId));
    }

    [Fact]
    public async Task Parallel_calls_make_one_request()
    {
        var gated = new GatedClient();
        var service = Service(gated);
        var start = new ManualResetEventSlim();
        var calls = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            start.Wait();
            return service.GetAsync(2544, CancellationToken.None);
        })).ToArray();
        start.Set();
        await Task.Delay(200);
        gated.Gate.SetResult();
        var results = await Task.WhenAll(calls);
        Assert.Equal(1, gated.Calls);
        Assert.All(results, r => Assert.Equal(2544, r!.PlayerId));
    }

    [Fact]
    public async Task Completed_call_does_not_pin_an_entry()
    {
        var service = Service();
        await service.GetAsync(2544, CancellationToken.None); // fetches
        Assert.Single(_client.Calls);
        await service.GetAsync(2544, CancellationToken.None); // fresh cache
        Assert.Single(_client.Calls);
        _clock.Now = _clock.Now.AddDays(31);
        await service.GetAsync(2544, CancellationToken.None); // stale: must refetch
        Assert.Equal(2, _client.Calls.Count);
    }

    [Fact]
    public async Task One_caller_cancelling_does_not_cancel_the_others()
    {
        var gated = new GatedClient();
        var service = Service(gated);
        using var cts = new CancellationTokenSource();
        var a = service.GetAsync(2544, cts.Token);
        var b = service.GetAsync(2544, CancellationToken.None);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
        gated.Gate.SetResult();
        Assert.Equal(2544, (await b)!.PlayerId);
        Assert.Equal(1, gated.Calls);
    }

    [Fact]
    public async Task Cache_write_failure_returns_the_fetched_bio()
    {
        Seed(_clock.Now.AddDays(-90));
        var n = 0;
        var service = new PlayerBioService(_client, () =>
        {
            var db = new PivotDb(_cs);
            if (++n == 2) db.Dispose(); // second open is the write: a disposed connection throws
            return db;
        }, _clock);
        Assert.Equal("Forward", (await service.GetAsync(2544, CancellationToken.None))!.Position);
    }

    [Fact]
    public async Task Cache_read_runs_off_the_calling_thread()
    {
        Seed(_clock.Now);
        using var release = new ManualResetEventSlim();
        var callerThread = Environment.CurrentManagedThreadId;
        var readThread = -1;
        var service = new PlayerBioService(_client, () =>
        {
            readThread = Environment.CurrentManagedThreadId;
            release.Wait(TimeSpan.FromSeconds(5)); // a database busy behind sync's write transaction
            return new PivotDb(_cs);
        }, _clock);

        var task = service.GetAsync(2544, CancellationToken.None); // must return without waiting on the database
        Assert.False(task.IsCompleted);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref readThread) != -1, TimeSpan.FromSeconds(5))); // the read started elsewhere
        release.Set();
        Assert.Equal("Old", (await task)!.Position);
        Assert.NotEqual(callerThread, readThread);
    }
}
