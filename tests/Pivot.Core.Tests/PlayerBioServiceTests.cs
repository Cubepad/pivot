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
        public async Task<IReadOnlyList<StatsTable>> GetAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Gate.Task;
            return [FakeStatsClient.Load("commonplayerinfo.json")];
        }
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
}
