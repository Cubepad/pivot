using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.StatSearch;

namespace Pivot.Core.ViewModels;

/// <summary>How the question on the page was read.</summary>
public enum StatReading { Words, Model }

/// <summary>
/// The advanced search results: reads the question, asks the on-device model only when some of it wasn't understood, runs
/// the query and keeps the chips. Work runs off the calling thread; the newest request wins.
/// </summary>
public partial class StatSearchViewModel : ObservableObject
{
    private readonly Func<PivotDb> _openDb;
    private readonly Func<DateOnly> _today;
    private readonly Action<Action> _dispatch;
    private readonly ILocalModel _model;
    private CancellationTokenSource? _cts;
    private int _version;

    [ObservableProperty] private string _question = "";
    [ObservableProperty] private bool _loading;
    /// <summary>True while the model is working, which takes seconds rather than milliseconds.</summary>
    [ObservableProperty] private bool _thinking;
    [ObservableProperty] private StatQuery? _query;
    [ObservableProperty] private StatResult? _result;
    [ObservableProperty] private IReadOnlyList<StatChip> _chips = [];
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private StatReading _reading;
    /// <summary>Words nobody understood, for "Didn't understand: …"; empty when all is well.</summary>
    [ObservableProperty] private string _unread = "";
    /// <summary>The question said nothing about stats.</summary>
    [ObservableProperty] private bool _notUnderstood;
    /// <summary>The model would help here but Windows hasn't set it up.</summary>
    [ObservableProperty] private bool _offerModel;
    [ObservableProperty] private bool _settingUp;
    [ObservableProperty] private string? _error;

    public StatSearchViewModel(Func<PivotDb> openDb, Func<DateOnly> today, Action<Action> dispatch, ILocalModel model)
    {
        _openDb = openDb;
        _today = today;
        _dispatch = dispatch;
        _model = model;
    }

    /// <summary>Reads and runs a question. Never faults: failures land in <see cref="Error"/>.</summary>
    public Task Ask(string question)
    {
        Question = question.Trim();
        return Start(async (version, ct) =>
        {
            var today = _today();
            StatParse read;
            using (var db = _openDb()) read = StatQueryParser.Parse(db, Question, today);

            StatQuery? better = null;
            var stuck = !read.Meaningful || read.Unread.Count > 0;
            var state = stuck && Question.Length > 0 ? SafeState() : LocalModelState.Unavailable;
            if (state == LocalModelState.Ready)
            {
                // What could be read shows at once; the model's additions follow in a few seconds.
                var first = read.Meaningful ? Run(read.Query) : null;
                Post(version, () =>
                {
                    Thinking = true;
                    Reading = StatReading.Words;
                    Unread = "";
                    NotUnderstood = false;
                    Show(first is null ? null : read.Query, first);
                });
                try
                {
                    if (await _model.AskAsync(StatQueryModel.Prompt(Question, today), StatQueryModel.Schema, ct).ConfigureAwait(false) is { } json)
                    {
                        using var db = _openDb();
                        better = StatQueryModel.Merge(db, Question, read, json, today);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception) { /* the plain reading still stands */ }
            }

            var helped = better is not null && (!read.Meaningful || !Same(better, read.Query));
            var query = helped ? better! : read.Meaningful ? read.Query : null;
            var result = query is null ? null : Run(query);
            Post(version, () =>
            {
                Reading = helped ? StatReading.Model : StatReading.Words;
                Unread = query is null ? "" : string.Join(", ", read.Unread.Where(w => !helped || !Uses(query, w)));
                NotUnderstood = query is null;
                OfferModel = state == LocalModelState.NeedsSetup;
                Show(query, result);
            });
        });
    }

    /// <summary>Runs a changed query: a chip taken out, another column to sort by, or a page coming back.</summary>
    public Task Change(StatQuery query) => Start((version, _) =>
    {
        var result = Run(query);
        Post(version, () => { NotUnderstood = false; Show(query, result); });
        return Task.CompletedTask;
    });

    /// <summary>Sorts by a column; the same column again turns the order round.</summary>
    public Task SortBy(string stat)
    {
        if (Query is not { } q) return Task.CompletedTask;
        return Change(q with { Sort = stat, Descending = q.Sort != stat || !q.Descending });
    }

    /// <summary>Asks Windows to set the model up, then reads the question again with it.</summary>
    public async Task SetUpModel()
    {
        if (SettingUp) return;
        SettingUp = true;
        var ready = false;
        try { ready = await _model.SetUpAsync(CancellationToken.None); }
        catch (Exception ex) { Error = ex.Message; }
        SettingUp = false;
        if (ready) await Ask(Question);
        else Error ??= "Windows couldn't set up its on-device AI.";
    }

    public void Cancel() => _cts?.Cancel();

    /// <summary>Brings back a page's state without reading the question again.</summary>
    public void Restore(string question, StatReading reading, string unread)
    {
        Question = question;
        Reading = reading;
        Unread = unread;
    }

    /// <summary>Whether a number the words alone couldn't place ended up in one of the model's limits.</summary>
    private static bool Uses(StatQuery query, string word) =>
        double.TryParse(word.TrimEnd('%'), System.Globalization.CultureInfo.InvariantCulture, out var n)
        && query.Conditions.Any(c => Math.Abs((StatNames.IsPercent(c.Stat) ? c.Value * 100 : c.Value) - n) < 0.01);

    /// <summary>Whether the model changed nothing: it only ever fills these.</summary>
    private static bool Same(StatQuery a, StatQuery b) =>
        a.Conditions.SequenceEqual(b.Conditions) && a.Players.SequenceEqual(b.Players) && a.Period == b.Period
        && a.SeasonType == b.SeasonType && a.Team == b.Team && a.Opponent == b.Opponent && a.Home == b.Home && a.Won == b.Won;

    private LocalModelState SafeState()
    {
        try { return _model.State; }
        catch (Exception) { return LocalModelState.Unavailable; }
    }

    private StatResult Run(StatQuery query)
    {
        using var db = _openDb();
        return StatQueryRunner.Run(db, query);
    }

    private void Show(StatQuery? query, StatResult? result)
    {
        Query = query;
        Chips = query is null ? [] : StatChips.For(query, query.Show == StatShow.Games ? 0 : result!.MinGames);
        CountText = query is null ? "" : StatChips.Count(query, result!);
        Result = result; // last: the page draws the table on this
    }

    private Task Start(Func<int, CancellationToken, Task> work)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var version = Interlocked.Increment(ref _version);
        Loading = true;
        Error = null;
        return Task.Run(async () =>
        {
            try { await work(version, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (Exception ex) { Post(version, () => Error = ex.Message); }
            finally { Post(version, () => { Thinking = false; Loading = false; }); }
        });
    }

    private void Post(int version, Action change) => _dispatch(() => { if (version == Volatile.Read(ref _version)) change(); });
}
