using Pivot.Core.Data;
using Pivot.Core.Stats;

namespace Pivot.Core.Tests;

public sealed class LeagueAveragesCacheTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-league-{Guid.NewGuid():N}.db");
    private readonly string _cs;
    private int _opens;

    public LeagueAveragesCacheTests()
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

    private PivotDb Open()
    {
        Interlocked.Increment(ref _opens);
        return new PivotDb(_cs);
    }

    [Fact]
    public async Task League_averages_cache_computes_once_until_invalidated()
    {
        var cache = new LeagueAveragesCache();
        Assert.False(cache.TryGet(out _));

        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => cache.GetAsync(Open))));

        Assert.Equal(1, _opens);
        Assert.All(results, r => Assert.Same(results[0], r));
        Assert.Same(results[0], await cache.GetAsync(Open));
        Assert.Equal(1, _opens);
        Assert.True(cache.TryGet(out var got));
        Assert.Same(results[0], got);

        cache.Invalidate();
        var again = await cache.GetAsync(Open);

        Assert.Equal(2, _opens);
        Assert.NotSame(results[0], again);
    }

    [Fact]
    public async Task Invalidate_keeps_the_last_good_value_readable()
    {
        var cache = new LeagueAveragesCache();
        var first = await cache.GetAsync(Open);

        cache.Invalidate();

        Assert.True(cache.TryGet(out var stale));
        Assert.Same(first, stale);
    }

    [Fact]
    public async Task Computation_runs_off_the_calling_thread()
    {
        var cache = new LeagueAveragesCache();
        var caller = Environment.CurrentManagedThreadId;
        var openedOn = -1;
        await cache.GetAsync(() => { openedOn = Environment.CurrentManagedThreadId; return Open(); });
        Assert.NotEqual(caller, openedOn);
    }

    [Fact]
    public async Task A_failed_computation_is_not_remembered()
    {
        var cache = new LeagueAveragesCache();
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync(() => throw new InvalidOperationException("boom")));
        Assert.False(cache.TryGet(out _));

        Assert.NotNull(await cache.GetAsync(Open));
        Assert.Equal(1, _opens);
    }

    [Fact]
    public async Task An_older_computation_finishing_late_never_overwrites_the_newer_value()
    {
        using var gate = new ManualResetEventSlim(false);
        var cache = new LeagueAveragesCache();
        var old = cache.GetAsync(() => { gate.Wait(TimeSpan.FromSeconds(20)); return Open(); }); // started before the sync finished

        cache.Invalidate();
        var fresh = await cache.GetAsync(Open);
        gate.Set();
        var late = await old;

        Assert.NotSame(fresh, late);
        Assert.True(cache.TryGet(out var current));
        Assert.Same(fresh, current);
    }
}
