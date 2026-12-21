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
    public void League_averages_cache_computes_once_until_invalidated()
    {
        var cache = new LeagueAveragesCache();

        var results = new LeagueAverages[16];
        Parallel.For(0, results.Length, i => results[i] = cache.Get(Open));

        Assert.Equal(1, _opens);
        Assert.All(results, r => Assert.Same(results[0], r));
        Assert.Same(results[0], cache.Get(Open));
        Assert.Equal(1, _opens);

        cache.Invalidate();
        var again = cache.Get(Open);

        Assert.Equal(2, _opens);
        Assert.NotSame(results[0], again);
    }

    [Fact]
    public void A_failed_computation_is_not_remembered()
    {
        var cache = new LeagueAveragesCache();
        Assert.Throws<InvalidOperationException>(() => cache.Get(() => throw new InvalidOperationException("boom")));

        Assert.NotNull(cache.Get(Open));
        Assert.Equal(1, _opens);
    }
}
