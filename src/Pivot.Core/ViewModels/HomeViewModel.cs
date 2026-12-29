using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Injuries;
using Pivot.Core.Live;
using Pivot.Core.Players;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

/// <summary>One conference's standings table on Home.</summary>
public sealed record HomeStandings(string Conference, IReadOnlyList<StandingRowVm> Rows);

/// <summary>
/// The Home page: the favourites' games, today's other games with the ones being played first, what favourite players did in
/// the past few days, the latest results before today (sparklines filling in as flows arrive) and a standings snapshot per conference. Reads run off the calling thread, one database per
/// read; state changes go through <c>dispatch</c>; the newest <see cref="Load"/> wins.
/// </summary>
public partial class HomeViewModel : ObservableObject
{
    public const string NoResultsText = "No recent games";
    public const string NoStandingsText = "Standings appear after the first sync";

    private const int StandingsCount = 10;
    private const int MaxFlowFetches = 15;
    /// <summary>A player's latest game older than this isn't news: they are injured, resting or between seasons.</summary>
    private const int PlayerGameDays = 3;
    private const int OnThisDayCount = 3;
    private const int TodayFirstCount = 6;
    internal const string DaySeparator = " · ";
    private const string LiveWord = "Live"; // GameStatusText's
    private const string GameWord = "game";
    private const string GamesWord = "games";
    private const string DateTextFormat = "dddd d MMMM";
    private const string ShortDateFormat = "d MMM";
    private const string CardDayFormat = "ddd d MMM";
    private static readonly TimeSpan CardLookAhead = TimeSpan.FromHours(24);
    private static readonly TimeSpan CardLookBack = TimeSpan.FromHours(3);
    private static readonly TimeSpan LongestGame = TimeSpan.FromHours(4);

    private readonly Func<PivotDb> _openDb;
    private readonly Action<Action> _dispatch;
    private readonly GameDetailsService _details;
    private readonly Func<DateOnly> _today;
    private readonly TimeZoneInfo _zone;
    private readonly CultureInfo _culture;
    private readonly TimeProvider _time;
    private readonly LiveScores? _live;
    private readonly MilestoneCache? _milestones;
    private readonly InjuryService? _injuries;
    private readonly WinChanceService? _chances;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private int _version;

    /// <summary>The day <see cref="Results"/> shows, always before today; null when no game has finished by then.</summary>
    [ObservableProperty]
    public partial DateOnly? ResultsDate { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<GameListItem> Results { get; set; } = [];

    /// <summary>
    /// Today's games that aren't in <see cref="YourTeams"/>, and any of last night's still being played: those under way first, then
    /// those to come, then the finished ones, a favourite's leading each.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<GameListItem> Today { get; set; } = [];

    /// <summary>The latest game of each favourite player who has played in the past three days, in the order the players were added.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SavedPerformance> YourPlayers { get; set; } = [];

    /// <summary>True with any favourite player, also when none of them has played lately.</summary>
    [ObservableProperty]
    public partial bool HasFavouritePlayers { get; set; }

    /// <summary>Who is hurt or away: the favourite players first, then those of the favourite teams, team by team.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<InjuryItem> Injuries { get; set; } = [];

    /// <summary>Players about to reach a career milestone, favourites first. On the first load after new games it follows the rest by a moment.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Milestone> Milestones { get; set; } = [];

    /// <summary>The best performances on this day in earlier years; empty on a day the NBA never plays.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SavedPerformance> OnThisDay { get; set; } = [];

    /// <summary>One card per favourite's next game or latest result (a shared game once), in favourites order.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GameListItem> YourTeams { get; set; } = [];

    /// <summary>The favourite team ids, in the order added.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<int> Favourites { get; set; } = [];

    [ObservableProperty]
    public partial bool HasFavourites { get; set; }

    /// <summary>The favourites' full conference tables (East first), or without favourites the top six of East and West.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<HomeStandings> Standings { get; set; } = [];

    /// <summary>Today's date, e.g. "Monday 10 February".</summary>
    [ObservableProperty]
    public partial string DateText { get; set; } = "";

    /// <summary>E.g. "3 games today" or "No games today · latest results 8 Feb".</summary>
    [ObservableProperty]
    public partial string Headline { get; set; } = "";

    [ObservableProperty]
    public partial bool ResultsEmpty { get; set; } = true;

    [ObservableProperty]
    public partial bool StandingsEmpty { get; set; } = true;

    /// <summary>True once a load has been applied; before that the empty texts must not show.</summary>
    [ObservableProperty]
    public partial bool IsLoaded { get; set; }

    /// <summary>Why the last load failed, or null.</summary>
    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public HomeViewModel(Func<PivotDb> openDb, Action<Action>? dispatch, GameDetailsService details, Func<DateOnly> today,
        TimeZoneInfo? zone = null, CultureInfo? culture = null, TimeProvider? time = null,
        LiveScores? live = null, MilestoneCache? milestones = null, InjuryService? injuries = null, WinChanceService? chances = null)
    {
        _chances = chances;
        _injuries = injuries;
        _milestones = milestones;
        _live = live;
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
        IReadOnlyList<SavedPerformance> YourPlayers, bool HasFavouritePlayers, IReadOnlyList<GameListItem> YourTeams, IReadOnlyList<int> Favourites,
        IReadOnlyList<HomeStandings> Standings, string DateText, string Headline, IReadOnlyList<string> FlowTargets, IReadOnlyList<Milestone>? Milestones,
        IReadOnlyList<SavedPerformance> OnThisDay, IReadOnlyList<InjuryItem> Injuries);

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
            if (snap.Milestones is null) FindMilestones(version);
            await FillExcitementAsync(snap, version, ct).ConfigureAwait(false);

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

    /// <summary>How exciting the results were, for those not known yet: ESPN answers in a second or two, all of them together.</summary>
    private async Task FillExcitementAsync(Snapshot snap, int version, CancellationToken ct)
    {
        if (_chances is null || GameRows.WithoutExcitement(snap.YourTeams.Concat(snap.Results).Concat(snap.Today)) is not { Count: > 0 } missing) return;
        var swings = await _chances.SwingsAsync(missing, ct).ConfigureAwait(false);
        if (swings.Count == 0) return;
        Post(version, () =>
        {
            YourTeams = GameRows.WithExcitement(YourTeams, swings);
            Results = GameRows.WithExcitement(Results, swings);
            Today = GameRows.WithExcitement(Today, swings);
        });
    }

    private void FindMilestones(int version)
    {
        try
        {
            using var db = _openDb();
            var found = _milestones!.Get(db, _today());
            Post(version, () => Milestones = found);
        }
        catch (Exception) { /* an extra: the page does without */ }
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
        var today = _today();
        var nowUtc = _time.GetUtcNow();
        using var db = _openDb();

        var favourites = FavouriteTeams.Load(db);
        var shown = new HashSet<string>();
        var yourTeams = new List<GameListItem>();
        foreach (var id in favourites)
        {
            var game = NextGame(db, id, today, nowUtc) ?? db.LatestFinishedTeamGame(id, today);
            if (game == null || !shown.Add(game.GameId)) continue;
            var day = game.Date.ToString(CardDayFormat, _culture);
            var card = WithRecords(db, Card(db, game, favourites, nowUtc));
            yourTeams.Add(game.Date == today ? card with { Day = "Today" } : card with { Day = day, Status = card.Status + DaySeparator + day });
        }

        var todayGames = db.GetGamesOn(today);
        // After midnight last night's late games go on under yesterday's date.
        var late = db.GetGamesOn(today.AddDays(-1)).Where(g => !GameStatusText.Played(g) && g.Status is not (GameStatus.Final or GameStatus.Postponed)
            && g.StartUtc is { } start && start <= nowUtc && start >= nowUtc - LongestGame);
        var todayRows = InOrder(late.Concat(todayGames).Where(g => shown.Add(g.GameId)).OrderBy(g => g.StartUtc ?? DateTimeOffset.MaxValue)
            .Select(g => WithRecords(db, Card(db, g, favourites, nowUtc))).ToList());

        var resultsDate = db.LatestFinishedGameDateOnOrBefore(today.AddDays(-1));
        var results = resultsDate is { } d ? Rows(db, db.GetGamesOn(d), shown, favourites, nowUtc) : new List<GameListItem>();
        var players = SavedViewModel.ReadLatestGames(db, today.AddDays(-PlayerGameDays));

        var targets = yourTeams.Concat(todayRows).Concat(results)
            .Where(r => GameRows.CanPreview(r) && r.Sparkline == null)
            .Select(r => r.GameId).Distinct().Take(MaxFlowFetches).ToList();
        return new Snapshot(resultsDate, results, todayRows, players, FavouritePlayers.Load(db).Count > 0, yourTeams, favourites, ReadStandings(db, favourites),
            today.ToString(DateTextFormat, _culture), HeadlineText(todayGames.Count, resultsDate), targets,
            _milestones is null ? [] : _milestones.Known(db, today),
            db.GetBestOnThisDay(today, OnThisDayCount).Select(p => SavedViewModel.ReadPerformance(db, p.GameId, p.PlayerId)).OfType<SavedPerformance>().ToList(), ReadInjuries(db, favourites));
    }

    private IReadOnlyList<InjuryItem> ReadInjuries(PivotDb db, IReadOnlyList<int> teams)
    {
        if (_injuries is null) return [];
        var (list, season) = (_injuries.Read(db), _injuries.Season);
        if (list.All.Count == 0) return [];
        return FavouritePlayers.Load(db).Select(id => list[id]).OfType<Injury>().Concat(teams.SelectMany(id => list.Of(db, id, season))).Distinct()
            .Select(i => i.Item(_injuries.Today, season, db.GetTeamSeason(i.TeamId, season)?.Abbreviation ?? "", _culture)).ToList();
    }

    /// <summary>Reads the injuries again; the page calls this when a new list has come.</summary>
    public void RefreshInjuries()
    {
        using var db = _openDb();
        if (ReadInjuries(db, FavouriteTeams.Load(db)) is var injuries && !injuries.SequenceEqual(Injuries)) Injuries = injuries;
    }

    private GameSummary? NextGame(PivotDb db, int teamId, DateOnly today, DateTimeOffset nowUtc) =>
        db.GetUnscoredTeamGames(teamId, today.AddDays(-1), today.AddDays(2)).FirstOrDefault(g =>
            g.Status == GameStatus.Live
            || (g.Status != GameStatus.Postponed && g.StartUtc is { } start && start >= nowUtc - CardLookBack && start <= nowUtc + CardLookAhead));

    private GameListItem Card(PivotDb db, GameSummary game, IReadOnlyList<int> favourites, DateTimeOffset nowUtc) =>
        GameRows.Build(db, game, _zone, _culture, nowUtc) with { AwayFavourite = favourites.Contains(game.AwayTeamId), HomeFavourite = favourites.Contains(game.HomeTeamId) };

    /// <summary>A favourite's card says how both teams are doing.</summary>
    private static GameListItem WithRecords(PivotDb db, GameListItem g) => !g.IsFavourites ? g : g with
    {
        AwayRecord = RecordLine(db, g.AwayTeamId, g.Season), HomeRecord = RecordLine(db, g.HomeTeamId, g.Season),
    };

    /// <summary>"18–11 · 5th in the East" that season; empty without standings.</summary>
    private static string RecordLine(PivotDb db, int teamId, string season) =>
        db.GetStandings(season).FirstOrDefault(s => s.TeamId == teamId) is not { } s ? ""
        : TeamStatText.Conference(s.Conference) is { } conference ? $"{WinLoss.Text(s.Wins, s.Losses)} · {TeamStatText.Ordinal(s.ConfRank)} in the {conference}"
        : WinLoss.Text(s.Wins, s.Losses);

    /// <summary>The day's rows minus the Your-teams games, favourites' games first (stable) and marked.</summary>
    private List<GameListItem> Rows(PivotDb db, IReadOnlyList<GameSummary> games, HashSet<string> shown, IReadOnlyList<int> favourites,
        DateTimeOffset nowUtc)
    {
        var rows = games.Where(g => !shown.Contains(g.GameId))
            .Select(g => Card(db, g, favourites, nowUtc))
            .ToList();
        return rows.Where(r => r.IsFavourites).Concat(rows.Where(r => !r.IsFavourites)).ToList();
    }

    /// <summary>Under way, then to come, then over; a favourite's first within each, otherwise the order they had.</summary>
    private static IReadOnlyList<GameListItem> InOrder(IReadOnlyList<GameListItem> games) =>
        games.OrderBy(g => Stage(g) * 2 + (g.IsFavourites ? 0 : 1)).ToList();

    private static int Stage(GameListItem g) => IsOn(g) ? 0 : g.Played || g.Live is not null || g.Status is "Final" or "Postponed" ? 2 : 1;

    /// <summary>Without live scores the schedule's word is all there is.</summary>
    private static bool IsOn(GameListItem g) => g.IsUnderWay || !g.Played && g.Live is null && g.Status == LiveWord;

    /// <summary>
    /// The part of <see cref="Today"/> to show before all of it is asked for: six games, or more when that many are under way or
    /// a favourite's. Everything when only one would be left out.
    /// </summary>
    public static IReadOnlyList<GameListItem> First(IReadOnlyList<GameListItem> today)
    {
        var must = today.Where(g => IsOn(g) || g.IsFavourites).ToHashSet();
        var room = TodayFirstCount - must.Count;
        var first = today.Where(g => must.Contains(g) || room-- > 0).ToList();
        return first.Count >= today.Count - 1 ? today : first;
    }

    private IReadOnlyList<HomeStandings> ReadStandings(PivotDb db, IReadOnlyList<int> favourites)
    {
        if (db.LatestStandingsSeason() is not { } season) return [];
        var standings = db.GetStandings(season);
        var tables = new List<HomeStandings>();
        foreach (var conference in new[] { "East", "West" })
        {
            // The top of the conference, then any favourite below it.
            var ranked = standings.Where(s => s.Conference == conference).OrderBy(s => s.ConfRank).ToList();
            var rows = ranked.Where((s, i) => i < StandingsCount || favourites.Contains(s.TeamId));
            tables.Add(new HomeStandings(conference, rows
                .Select(s => StandingsFormat.Row(s, db.GetTeamSeason(s.TeamId, season), s.ConfRank, s.GamesBack, conference, season))
                .ToList()));
        }
        return tables;
    }

    private string HeadlineText(int gamesToday, DateOnly? latestResults) =>
        gamesToday > 0 ? $"{gamesToday} {(gamesToday == 1 ? GameWord : GamesWord)} today"
        : latestResults is { } d ? $"No games today · latest results {d.ToString(ShortDateFormat, _culture)}"
        : "No games synced yet";

    private void Apply(Snapshot s)
    {
        ResultsDate = s.ResultsDate;
        Results = Live(s.Results);
        Today = InOrder(Live(s.Today));
        HasFavouritePlayers = s.HasFavouritePlayers;
        YourPlayers = s.YourPlayers;
        OnThisDay = s.OnThisDay;
        Injuries = s.Injuries;
        if (s.Milestones is { } milestones) Milestones = milestones;
        YourTeams = Live(s.YourTeams);
        Favourites = s.Favourites;
        HasFavourites = s.Favourites.Count > 0;
        Standings = s.Standings;
        DateText = s.DateText;
        Headline = s.Headline;
        ResultsEmpty = s.Results.Count == 0;
        StandingsEmpty = s.Standings.Count == 0 || s.Standings.All(t => t.Rows.Count == 0);
        ErrorMessage = null;
        IsLoaded = true; // last, so a page showing empty texts sees the lists first
    }

    private IReadOnlyList<GameListItem> Live(IReadOnlyList<GameListItem> rows) => _live is null ? rows : GameRows.WithLive(rows, _live.Games);

    /// <summary>Puts the current live scores on the cards; the page calls this when they change.</summary>
    public void ShowLive()
    {
        // The same list comes back when nothing in it changed, and setting it again raises nothing.
        Results = Live(Results);
        if (Live(Today) is var today && !ReferenceEquals(today, Today)) Today = InOrder(today); // one may have started or ended
        YourTeams = Live(YourTeams);
    }

    /// <summary>
    /// Fetches the flow of a played game that has none yet (for the hover preview). True when the game now has one.
    /// False without a fetch for an unknown, unplayed or flow-less-by-NBA game. Uses the current load's token and version,
    /// so <see cref="Cancel"/> or a newer load drops the result.
    /// </summary>
    public async Task<bool> RequestFlow(string gameId)
    {
        var item = YourTeams.Concat(Results).Concat(Today).FirstOrDefault(g => g.GameId == gameId);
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
                YourTeams = YourTeams.Select(g => g.GameId == gameId ? KeepDay(g, GameRows.WithDetails(g, details)) : g).ToList();
                Results = Results.Select(g => g.GameId == gameId ? GameRows.WithDetails(g, details) : g).ToList();
                Today = Today.Select(g => g.GameId == gameId ? GameRows.WithDetails(g, details) : g).ToList();
            });
            return details.Flow != null;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception) { return false; }
    }

    /// <summary>A Your-teams card's " · Sat 8 Feb" suffix survives the status text a flow brings ("Final/OT").</summary>
    private static GameListItem KeepDay(GameListItem before, GameListItem after)
    {
        var at = before.Status.IndexOf(DaySeparator, StringComparison.Ordinal);
        return at < 0 ? after : after with { Status = after.Status + before.Status[at..] };
    }

    private void Fill(string gameId, GameFlow flow)
    {
        YourTeams = YourTeams.Select(r => r.GameId == gameId ? KeepDay(r, GameRows.WithFlow(r, flow)) : r).ToList();
        Results = Results.Select(r => r.GameId == gameId ? GameRows.WithFlow(r, flow) : r).ToList();
        Today = Today.Select(r => r.GameId == gameId ? GameRows.WithFlow(r, flow) : r).ToList();
    }
}
