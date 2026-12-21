using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Games;

namespace Pivot.Core.ViewModels;

/// <summary>
/// The Home page: the latest day's results (sparklines filling in as flows arrive), today's games, the newest saved
/// comparisons and a top-six standings snapshot per conference. Reads run off the calling thread, one database per
/// read; state changes go through <c>dispatch</c>; the newest <see cref="Load"/> wins.
/// </summary>
public partial class HomeViewModel : ObservableObject
{
    public const string NoResultsText = "No recent games";
    public const string NoSavedText = "No saved comparisons yet";
    public const string NoStandingsText = "Standings appear after the first sync";

    private const int SavedCount = 5;
    private const int StandingsCount = 6;
    private const int MaxFlowFetches = 15;

    private readonly Func<PivotDb> _openDb;
    private readonly Action<Action> _dispatch;
    private readonly GameDetailsService _details;
    private readonly Func<DateOnly> _today;
    private readonly TimeZoneInfo _zone;
    private readonly CultureInfo _culture;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private int _version;

    /// <summary>The day <see cref="Results"/> shows; null when no game has finished yet.</summary>
    [ObservableProperty]
    public partial DateOnly? ResultsDate { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<GameListItem> Results { get; set; } = [];

    /// <summary>Today's games, only when today is not the results day.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GameListItem> Today { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<SavedItem> Saved { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<StandingRowVm> East { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<StandingRowVm> West { get; set; } = [];

    [ObservableProperty]
    public partial bool ResultsEmpty { get; set; } = true;

    [ObservableProperty]
    public partial bool SavedEmpty { get; set; } = true;

    [ObservableProperty]
    public partial bool StandingsEmpty { get; set; } = true;

    /// <summary>True once a load has been applied; before that the empty texts must not show.</summary>
    [ObservableProperty]
    public partial bool IsLoaded { get; set; }

    /// <summary>Why the last load failed, or null.</summary>
    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public HomeViewModel(Func<PivotDb> openDb, Action<Action>? dispatch, GameDetailsService details, Func<DateOnly> today,
        TimeZoneInfo? zone = null, CultureInfo? culture = null, TimeProvider? time = null)
    {
        _openDb = openDb;
        _dispatch = dispatch ?? (a => a());
        _details = details;
        _today = today;
        _zone = zone ?? TimeZoneInfo.Local;
        _culture = culture ?? CultureInfo.CurrentCulture;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Re-reads everything, e.g. after a sync.</summary>
    public Task Refresh() => Load();

    /// <summary>
    /// Reads the page off the calling thread, then fetches missing flows one game at a time. The task ends when the
    /// pass does (or is cancelled). A newer load, or <see cref="Cancel"/>, stops this one and drops its late results.
    /// </summary>
    public Task Load()
    {
        CancellationTokenSource cts;
        int version;
        lock (_gate)
        {
            _cts?.Cancel();
            _cts = cts = new CancellationTokenSource();
            version = ++_version;
        }
        return Task.Run(() => RunAsync(version, cts.Token));
    }

    /// <summary>Stops any load in progress; the page calls this when it unloads.</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _version++;
        }
    }

    private sealed record Snapshot(DateOnly? ResultsDate, IReadOnlyList<GameListItem> Results, IReadOnlyList<GameListItem> Today,
        IReadOnlyList<SavedItem> Saved, IReadOnlyList<StandingRowVm> East, IReadOnlyList<StandingRowVm> West, IReadOnlyList<string> FlowTargets);

    private async Task RunAsync(int version, CancellationToken ct)
    {
        try
        {
            Snapshot snap;
            try { snap = Read(); }
            catch (Exception ex)
            {
                Post(version, () => ErrorMessage = ex.Message);
                return;
            }
            if (ct.IsCancellationRequested) return;
            Post(version, () => Apply(snap));

            foreach (var id in snap.FlowTargets)
            {
                ct.ThrowIfCancellationRequested();
                var details = await _details.GetAsync(id, ct).ConfigureAwait(false);
                if (details.Flow is { } flow) Post(version, () => Fill(id, flow));
                // Nothing came back and NBA.com didn't say "none exists": most likely offline. Don't try the rest.
                else if (!details.FlowUnavailable) break;
            }
        }
        catch (OperationCanceledException) { /* a newer load or Cancel() */ }
        catch (Exception) { /* sparklines are decoration: the rows stay as they are */ }
    }

    private void Post(int version, Action change)
    {
        try
        {
            _dispatch(() =>
            {
                if (version != Volatile.Read(ref _version)) return;
                change();
            });
        }
        catch (Exception) { /* a dispatcher that is shutting down must not leave an unobserved exception */ }
    }

    private Snapshot Read()
    {
        var now = _today();
        var nowUtc = _time.GetUtcNow();
        using var db = _openDb();

        var resultsDate = db.LatestFinishedGameDateOnOrBefore(now);
        var results = resultsDate is { } d
            ? db.GetGamesOn(d).Select(g => GameRows.Build(db, g, _zone, _culture, nowUtc)).ToList()
            : new List<GameListItem>();
        var today = resultsDate == now
            ? new List<GameListItem>()
            : db.GetGamesOn(now).Select(g => GameRows.Build(db, g, _zone, _culture, nowUtc)).ToList();
        var saved = SavedViewModel.ReadItems(db, SavedCount);

        List<StandingRowVm> east = [], west = [];
        if (db.LatestStandingsSeason() is { } season)
        {
            var standings = db.GetStandings(season);
            List<StandingRowVm> Top(string conference) => standings.Where(s => s.Conference == conference)
                .OrderBy(s => s.ConfRank).Take(StandingsCount)
                .Select(s => StandingsFormat.Row(s, db.GetTeamSeason(s.TeamId, season), s.ConfRank, s.GamesBack, conference, season))
                .ToList();
            east = Top("East");
            west = Top("West");
        }

        var targets = results
            .Where(r => GameRows.CanPreview(r) && r.Sparkline == null)
            .Take(MaxFlowFetches).Select(r => r.GameId).ToList();
        return new Snapshot(resultsDate, results, today, saved, east, west, targets);
    }

    private void Apply(Snapshot s)
    {
        ResultsDate = s.ResultsDate;
        Results = s.Results;
        Today = s.Today;
        Saved = s.Saved;
        East = s.East;
        West = s.West;
        ResultsEmpty = s.Results.Count == 0;
        SavedEmpty = s.Saved.Count == 0;
        StandingsEmpty = s.East.Count == 0 && s.West.Count == 0;
        ErrorMessage = null;
        IsLoaded = true; // last, so a page showing empty texts sees the lists first
    }

    /// <summary>
    /// Fetches the flow of a played game that has none yet (for the hover preview). True when the game now has one.
    /// False without a fetch for an unknown, unplayed or flow-less-by-NBA game. Uses the current load's token and version,
    /// so <see cref="Cancel"/> or a newer load drops the result.
    /// </summary>
    public async Task<bool> RequestFlow(string gameId)
    {
        var item = Results.Concat(Today).FirstOrDefault(g => g.GameId == gameId);
        if (item == null || !GameRows.CanPreview(item)) return false;
        if (item.Sparkline != null) return true;
        CancellationToken ct;
        int version;
        lock (_gate)
        {
            if (_cts == null) return false;
            ct = _cts.Token;
            version = _version;
        }
        try
        {
            var details = await _details.GetAsync(gameId, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return false;
            Post(version, () =>
            {
                Results = Results.Select(g => g.GameId == gameId ? GameRows.WithDetails(g, details) : g).ToList();
                Today = Today.Select(g => g.GameId == gameId ? GameRows.WithDetails(g, details) : g).ToList();
            });
            return details.Flow != null;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception) { return false; }
    }

    private void Fill(string gameId, GameFlow flow) =>
        Results = Results.Select(r => r.GameId == gameId ? GameRows.WithFlow(r, flow) : r).ToList();
}
