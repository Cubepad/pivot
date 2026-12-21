using Pivot.Core.Data;

namespace Pivot.Core.Stats;

/// <summary>
/// League averages are read over every team game line, which takes a while: compute them once and share the result.
/// <see cref="Get"/> blocks while the first computation runs, so call it (or warm it) off the UI thread.
/// <see cref="Invalidate"/> after a sync, since new games change the averages.
/// </summary>
public sealed class LeagueAveragesCache
{
    private readonly object _gate = new();
    private Lazy<LeagueAverages>? _current;

    /// <summary>The cached averages, computed with a database from <paramref name="openDb"/> (disposed after) on first use.</summary>
    public LeagueAverages Get(Func<PivotDb> openDb)
    {
        Lazy<LeagueAverages> lazy;
        lock (_gate)
        {
            lazy = _current ??= new Lazy<LeagueAverages>(() =>
            {
                using var db = openDb();
                return db.GetLeagueAverages();
            }, LazyThreadSafetyMode.ExecutionAndPublication);
        }
        try { return lazy.Value; }
        catch
        {
            // A failed computation is not remembered: the next call tries again.
            lock (_gate)
            {
                if (ReferenceEquals(_current, lazy)) _current = null;
            }
            throw;
        }
    }

    /// <summary>Drops the cached value; a computation already running is not reused by later calls.</summary>
    public void Invalidate()
    {
        lock (_gate) _current = null;
    }
}
