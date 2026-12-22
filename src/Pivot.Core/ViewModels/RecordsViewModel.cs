using System.Collections.Concurrent;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.StatSearch;

namespace Pivot.Core.ViewModels;

/// <summary>
/// The records and milestones on the advanced search page. Holders come in as they are found, a few at a time, off the
/// calling thread; changing the scope or leaving stops the search for the rest.
/// </summary>
public partial class RecordsViewModel : ObservableObject
{
    private const int AtOnce = 3;

    private readonly Func<PivotDb> _openDb;
    private readonly Func<DateOnly> _today;
    private readonly Action<Action> _dispatch;
    private readonly StatRecordsCache _cache;
    private CancellationTokenSource? _cts;

    public RecordsViewModel(Func<PivotDb> openDb, Func<DateOnly> today, Action<Action> dispatch, StatRecordsCache cache)
    {
        _openDb = openDb;
        _today = today;
        _dispatch = dispatch;
        _cache = cache;
    }

    /// <summary>Since 1996-97 rather than this season.</summary>
    [ObservableProperty] public partial bool AllTime { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }

    public IReadOnlyList<RecordPick> Picks => AllTime ? StatRecords.AllTime : StatRecords.ThisSeason;

    /// <summary>Raised through the dispatcher for each holder found, in no particular order.</summary>
    public event Action<RecordHolder>? Found;

    /// <summary>Finds every holder of the scope. Never faults: a failure lands in <see cref="Error"/>.</summary>
    public Task Load()
    {
        Cancel();
        var cts = _cts = new CancellationTokenSource();
        var (picks, today) = (Picks, _today());
        Error = null;
        void Post(Action change) => _dispatch(() => { if (!cts.IsCancellationRequested) change(); });
        return Task.Run(() =>
        {
            try
            {
                string stamp;
                using (var db = _openDb()) stamp = StatRecordsCache.Stamp(db, today);
                var left = new List<RecordPick>();
                foreach (var pick in picks)
                    if (_cache.TryGet(pick, stamp, out var known)) Post(() => Found?.Invoke(known));
                    else left.Add(pick);
                if (left.Count == 0) return;
                // Each worker has its own connection, and they take the records in the order the page shows them.
                Parallel.ForEach(Partitioner.Create(left, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = cts.Token }, _openDb, (RecordPick pick, ParallelLoopState _, PivotDb db) =>
                {
                    var holder = StatRecords.Find(db, pick, today);
                    _cache.Keep(holder, stamp);
                    Post(() => Found?.Invoke(holder));
                    return db;
                }, db => db.Dispose());
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Post(() => Error = (ex as AggregateException)?.InnerException?.Message ?? ex.Message); }
        });
    }

    public void Cancel() => _cts?.Cancel();
}
