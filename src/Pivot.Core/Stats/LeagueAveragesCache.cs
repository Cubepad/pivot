using Pivot.Core.Data;

namespace Pivot.Core.Stats;

/// <summary>
/// League averages are read over every team game line, which takes a while: compute them once, off the calling thread, and
/// share the result. Nothing here blocks: <see cref="TryGet"/> returns what is known now and <see cref="GetAsync"/> computes
/// on the thread pool. <see cref="Invalidate"/> (after a sync) marks the value out of date but keeps it as the last good one,
/// so readers see slightly stale averages instead of none while the new ones are computed.
/// </summary>
public sealed class LeagueAveragesCache
{
    private readonly object _gate = new();
    private Task<LeagueAverages>? _task; // the computation for the current version, running or done
    private LeagueAverages? _last; // the last good value, possibly out of date
    private int _lastVersion = -1; // the version the last good value was computed for
    private int _version;

    /// <summary>True with the last good value (fresh or out of date); false before anything has been computed.</summary>
    public bool TryGet(out LeagueAverages value)
    {
        lock (_gate)
        {
            value = _last!;
            return _last != null;
        }
    }

    /// <summary>
    /// The up-to-date averages. Computed once on the thread pool with a database from <paramref name="openDb"/> (disposed after);
    /// concurrent callers share the computation. A failed computation is not remembered: the next call tries again.
    /// </summary>
    public Task<LeagueAverages> GetAsync(Func<PivotDb> openDb)
    {
        lock (_gate)
        {
            return _task ??= Compute(openDb, _version);
        }
    }

    private async Task<LeagueAverages> Compute(Func<PivotDb> openDb, int version)
    {
        try
        {
            var result = await Task.Run(() =>
            {
                using var db = openDb();
                return db.GetLeagueAverages();
            }).ConfigureAwait(false);
            lock (_gate)
            {
                // A computation that began before an Invalidate may finish after the newer one: never let it overwrite.
                if (version >= _lastVersion)
                {
                    _last = result;
                    _lastVersion = version;
                }
            }
            return result;
        }
        catch
        {
            lock (_gate)
            {
                if (_version == version) _task = null;
            }
            throw;
        }
    }

    /// <summary>Marks the value out of date; the last good one stays readable through <see cref="TryGet"/>.</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _version++;
            _task = null;
        }
    }
}
