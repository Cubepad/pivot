using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Awards;
using Pivot.Core.Data;
using Pivot.Core.Quarters;
using Pivot.Core.SeasonFeeds;
using Pivot.Core.StatSearch;

namespace Pivot.Core.ViewModels;

/// <summary>How the question on the page was read: by the parser alone, with the model's help, or with the model asked in vain.</summary>
public enum StatReading { Words, Model, Tried }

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
    private readonly AppSettings? _settings;
    private readonly AwardsService? _awards;
    private readonly QuarterStatsService? _quarters;
    private readonly SeasonFeedService? _feeds;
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
    /// <summary>Who read the question, in words. Every search says so, so that it shows whether the model is worth having.</summary>
    public string ReaderText => Reading switch
    {
        StatReading.Model => $"On-device AI helped: it read this as \u201c{ReadAs}\u201d",
        StatReading.Tried => "On-device AI tried, no change",
        _ => "Built-in reader",
    };
    /// <summary>Words nobody understood, for "Didn't understand: …"; empty when all is well.</summary>
    [ObservableProperty] private string _unread = "";
    /// <summary>The model's plainer wording of the question, when it was used; empty otherwise.</summary>
    [ObservableProperty] private string _readAs = "";
    /// <summary>Why some of them can't be answered; empty when Pivot simply doesn't know them.</summary>
    [ObservableProperty] private string _missing = "";
    /// <summary>The question said nothing about stats.</summary>
    [ObservableProperty] private bool _notUnderstood;
    /// <summary>The model would help here but Windows hasn't set it up.</summary>
    [ObservableProperty] private bool _offerModel;
    [ObservableProperty] private bool _settingUp;
    [ObservableProperty] private string? _error;
    /// <summary>The answer to a question about awards or the draft; <see cref="Result"/> is null then.</summary>
    [ObservableProperty] private HonourResult? _honours;
    /// <summary>Awards that couldn't be fetched, or that aren't all in yet; empty when the answer is whole.</summary>
    [ObservableProperty] private string _honoursNote = "";
    /// <summary>Quarters that are on their way or couldn't be fetched, or don't go back far enough; empty when the answer is whole.</summary>
    [ObservableProperty] private string _quartersNote = "";

    public StatSearchViewModel(Func<PivotDb> openDb, Func<DateOnly> today, Action<Action> dispatch, ILocalModel model, AppSettings? settings = null, AwardsService? awards = null,
        QuarterStatsService? quarters = null, SeasonFeedService? feeds = null)
    {
        _openDb = openDb;
        _today = today;
        _dispatch = dispatch;
        _model = model;
        _settings = settings;
        _awards = awards;
        _quarters = quarters;
        _feeds = feeds;
    }

    /// <summary>Reads and runs a question. Never faults: failures land in <see cref="Error"/>.</summary>
    public Task Ask(string question)
    {
        Question = question.Trim();
        return Start(async (version, ct) =>
        {
            var today = _today();
            HonourParse? honours;
            using (var db = _openDb()) honours = HonourQuestions.Read(db, Question, today);
            if (honours is not null)
            {
                await AnswerHonours(honours, version, ct).ConfigureAwait(false);
                return;
            }
            StatParse read;
            var era = _settings?.Era ?? SeasonEra.All;
            using (var db = _openDb()) read = StatQueryParser.Parse(db, Question, today);
            read = read with { Query = read.Query.Within(era) };

            StatQuery? better = null;
            StatResult? first = null;
            string? reworded = null;
            // Words that are understood but can't be answered are not worth the model's time.
            var stuck = read.Puzzling;
            var state = stuck && Question.Length > 0 ? SafeState() : LocalModelState.Unavailable;
            var asked = state == LocalModelState.Ready;
            if (asked)
            {
                // What could be read shows at once; the model's additions follow in a few seconds.
                first = read.Meaningful ? Run(read.Query) : null;
                Post(version, () =>
                {
                    Thinking = true;
                    Reading = StatReading.Words;
                    Unread = Missing = "";
                    NotUnderstood = false;
                    Show(first is null ? null : read.Query, first);
                });
                try
                {
                    if (await _model.AskAsync(StatQueryModel.Prompt(Question), ct).ConfigureAwait(false) is { } answer)
                    {
                        using var db = _openDb();
                        better = StatQueryModel.Merge(db, Question, read, answer, today)?.Within(era);
                        reworded = StatQueryModel.Sentence(answer);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception) { /* the plain reading still stands */ }
            }

            var helped = better is not null && (!read.Meaningful || !Same(better, read.Query));
            var query = helped ? better! : read.Meaningful ? read.Query : null;
            var result = query is null ? null : !helped && first is not null ? first : Run(query);
            // Results that are there are never given up for a reading that finds nothing.
            if (helped && result is { Total: 0 } && first is { Total: > 0 }) (helped, query, result) = (false, read.Query, first);
            Post(version, () =>
            {
                Reading = helped ? StatReading.Model : asked ? StatReading.Tried : StatReading.Words;
                if (asked) _settings?.CountAi(helped); // a question left before its answer never gets here
                ReadAs = helped ? reworded ?? "" : "";
                // Once the model has had its say, only what Pivot has no data for is left out.
                Unread = query is null ? "" : string.Join(", ", helped ? read.Impossible : read.Unread);
                Missing = string.Join(" ", read.Missing);
                NotUnderstood = query is null;
                OfferModel = state == LocalModelState.NeedsSetup;
                Show(query, result);
            });
            if (query is not null) await Fill(query, result!, version, ct).ConfigureAwait(false);
        });
    }

    /// <summary>Awards or the draft. Players who are named are asked about first when they haven't been.</summary>
    private async Task AnswerHonours(HonourParse read, int version, CancellationToken ct)
    {
        var q = read.Query;
        var unknown = new List<string>();
        if (q.Show != HonourShow.Draft && _awards is not null)
            foreach (var p in q.Players)
                if (!await _awards.EnsureAsync(p.Id, ct).ConfigureAwait(false)) unknown.Add(p.Name);
        HonourResult result;
        using (var db = _openDb()) result = HonourRunner.Run(db, q);
        var note = unknown.Count > 0 ? $"Couldn't get awards from NBA.com for {string.Join(" and ", unknown)}."
            : result.IsPartial ? $"Awards are still downloading: {result.Checked:N0} of {result.Players:N0} players so far, the best known first." : "";
        Post(version, () =>
        {
            Reading = StatReading.Words;
            (ReadAs, OfferModel, NotUnderstood) = ("", false, false);
            Unread = string.Join(", ", read.Unread);
            Missing = string.Join(" ", read.Missing);
            (Query, Result) = (null, null);
            Chips = HonourRunner.Chips(q);
            CountText = HonourRunner.Count(result);
            HonoursNote = note;
            Honours = result; // last: the page draws the list on this
        });
    }

    /// <summary>Runs a changed query: a chip taken out, another column to sort by, or a page coming back.</summary>
    public Task Change(StatQuery query) => Start(async (version, ct) =>
    {
        query = StatFeeds.Changed(query);
        var result = Run(query);
        Post(version, () => { NotUnderstood = false; Show(query, result); });
        await Fill(query, result, version, ct).ConfigureAwait(false);
    });

    private Task Fill(StatQuery query, StatResult result, int version, CancellationToken ct) =>
        StatFeeds.Of(query) is { } feed ? FillFeed(feed, query, result, version, ct) : FillQuarters(query, result, version, ct);

    /// <summary>Fetches the clutch stats or ratings of the seasons in question that aren't stored, newest first, and shows the list again after each.</summary>
    private async Task FillFeed(SeasonFeed feed, StatQuery query, StatResult result, int version, CancellationToken ct)
    {
        if (_feeds is null) return;
        var what = feed == SeasonFeed.Clutch ? "clutch stats" : "ratings";
        var type = query.SeasonType ?? SeasonTypes.Regular;
        IReadOnlyList<string> seasons, lacking;
        using (var db = _openDb())
        {
            seasons = StatFeeds.SeasonsOf(db, query);
            lacking = _feeds.Lacking(db, feed, seasons, type);
        }
        var failed = new List<string>();
        for (var i = 0; i < lacking.Count; i++)
        {
            var (have, shown) = (seasons.Count - lacking.Count + i - failed.Count, result);
            Post(version, () =>
            {
                QuartersNote = seasons.Count == 1 ? $"Getting the {what} of {seasons[0]} from NBA.com\u2026" : $"Getting {what} from NBA.com: {have} of {seasons.Count} seasons so far, the newest first.";
                Loading = shown.Rows.Count == 0; // what is there can be used meanwhile
            });
            if (!await _feeds.EnsureAsync(feed, lacking[i], type, 0, ct).ConfigureAwait(false))
            {
                failed.Add(lacking[i]);
                if (failed.Count == 3) { failed.AddRange(lacking.Skip(i + 1)); break; } // offline: no use asking for the rest
                continue;
            }
            var next = Run(query);
            if (next.SameAs(result)) continue;
            result = next;
            Post(version, () => Show(query, next));
        }
        var note = failed.Count == 0 ? "" : $"Couldn't get the {what} of {(failed.Count == 1 ? failed[0] : $"{failed.Count} seasons")} from NBA.com. Search again to retry.";
        Post(version, () => QuartersNote = note);
    }

    /// <summary>
    /// Fetches the quarters a question needs, and shows the list again after each season. The rest still comes in when
    /// the page is left, so the question can be asked again later.
    /// </summary>
    private async Task FillQuarters(StatQuery query, StatResult result, int version, CancellationToken ct)
    {
        if (query.Part is null || _quarters is null) return;
        IReadOnlyList<string> seasons, lacking;
        var note = "";
        using (var db = _openDb())
        {
            seasons = QuarterStatsService.SeasonsOf(db, query);
            lacking = _quarters.Lacking(db, seasons);
            var first = Seasons.First(query.Era) ?? query.Period.FirstSeason ?? (query.Period.From is { } from ? Seasons.Current(from) : Seasons.Format(Seasons.FirstStartYear));
            if (!Seasons.HasPlayByPlay(first) && query.Players.Any(p => db.GetPlayer(p.Id)?.FromYear < Seasons.PlayByPlayStartYear)) note = StatChips.QuartersStart + ".";
        }
        var coming = _quarters.Fetch(lacking);
        var failed = new List<string>();
        for (var i = 0; i < coming.Count; i++)
        {
            var (have, shown) = (seasons.Count - lacking.Count + i - failed.Count, result);
            Post(version, () =>
            {
                QuartersNote = seasons.Count == 1 ? $"Getting the quarters of {seasons[0]} from NBA.com\u2026"
                    : $"Getting quarters from NBA.com: {have} of {seasons.Count} seasons so far, the newest first.";
                Loading = shown.Rows.Count == 0; // what is there can be used meanwhile
            });
            if (!await coming[i].WaitAsync(ct).ConfigureAwait(false))
            {
                failed.Add(lacking[i]);
                continue;
            }
            var next = Run(query);
            if (next.SameAs(result)) continue;
            result = next;
            Post(version, () => Show(query, next));
        }
        if (failed.Count > 0) note = $"Couldn't get the quarters of {(failed.Count == 1 ? failed[0] : $"{failed.Count} seasons")} from NBA.com. Search again to retry.";
        Post(version, () => QuartersNote = note);
    }

    /// <summary>Runs the question on the page again within the era chosen in the settings.</summary>
    public Task ApplyEra() => Query is { SpansEras: true } q ? Change(q.Within(_settings?.Era ?? SeasonEra.All)) : Task.CompletedTask;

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
    public void Restore(string question, StatReading reading, string unread, string missing = "", string readAs = "")
    {
        Question = question;
        Reading = reading;
        Unread = unread;
        Missing = missing;
        ReadAs = readAs;
    }

    /// <summary>Whether the model changed nothing: it only ever fills these.</summary>
    private static bool Same(StatQuery a, StatQuery b) =>
        a.Conditions.SequenceEqual(b.Conditions) && a.Players.SequenceEqual(b.Players) && a.Period == b.Period
        && a.SeasonType == b.SeasonType && a.Team == b.Team && a.Opponent == b.Opponent && a.Home == b.Home && a.Won == b.Won
        && (a.Sort, a.Descending, a.Show, a.Position, a.Round, a.Side, a.SeriesGame, a.Stakes, a.BySeason, a.BySeries, a.Part) == (b.Sort, b.Descending, b.Show, b.Position, b.Round, b.Side, b.SeriesGame, b.Stakes, b.BySeason, b.BySeries, b.Part);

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
        Honours = null;
        Query = query;
        Chips = query is null ? [] : StatChips.For(query, query.Show == StatShow.Games ? 0 : result!.MinGames);
        CountText = query is null ? "" : StatChips.Count(query, result!) + (StatChips.Note(query) is { Length: > 0 } note ? " \u00b7 " + note : "");
        Result = result; // last: the page draws the table on this
    }

    private Task Start(Func<int, CancellationToken, Task> work)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var version = Interlocked.Increment(ref _version);
        Loading = true;
        Error = null;
        QuartersNote = "";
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
