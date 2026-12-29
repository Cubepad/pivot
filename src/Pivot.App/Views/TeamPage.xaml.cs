using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core;
using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Stats;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>A row of a team stat card.</summary>
public sealed record TeamStatItem(string Label, string Value, string Place, string Rank, double Standing, Brush Brush)
{
    public string AutomationName => $"{Label}: {Value}, rank {Rank}";
    public GridLength Fill => new(Standing, GridUnitType.Star);
    public GridLength Rest => new(1 - Standing, GridUnitType.Star);
}

/// <summary>A group of team stats.</summary>
public sealed record TeamStatCard(string Title, IReadOnlyList<TeamStatItem> Rows);

/// <summary>A game in the team's schedule. Clicking it opens <see cref="GameId"/>.</summary>
public sealed record ScheduleRowItem(string GameId, string Date, string Matchup, string Result, string Score,
    string Tag, Visibility TagVisibility, string Season, string AutomationName, int OppTeamId, string OppAbbr)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

/// <summary>A game still to play in the team's schedule. Clicking it opens <see cref="GameId"/>.</summary>
public sealed record UpcomingRowItem(string GameId, string Date, string Matchup, string StatusText, int OppTeamId, string OppAbbr,
    string Season, string AutomationName)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

/// <summary>A line of the splits table: a group heading or a split. Exactly one of the two visibilities is Visible.</summary>
public sealed record SplitLineItem(string Heading, Visibility HeadingVisibility, Visibility RowVisibility,
    string Label, string WinLoss, string WinPct, string Pts, string OppPts, string Net, string AutomationName)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

/// <summary>A player on the roster, as a card or a row. It opens the Player page; "+" adds the player to Compare.</summary>
/// <param name="Position">"Guard-Forward"; "" when unknown.</param>
public sealed record RosterItem(int PlayerId, int TeamId, string Season, string Name, string Position, string Games, string Min, string Pts, string Reb, string Ast,
    string FgPct, string Fg3Pct, string PlusMinus, string AddLabel, string AutomationName, double Score)
{
    /// <summary>What keeps the player out, or may; null for a healthy one.</summary>
    public Core.Injuries.InjuryItem? Injury { get; init; }

    /// <summary>The list's second line: the position, or the injury instead.</summary>
    public string PositionOrInjury => Injury?.Text ?? Position;
    public Visibility SecondLineVisibility => PositionOrInjury.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility OutVisibility => Injury is { IsOut: true } ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DayToDayVisibility => Injury is { IsOut: false } ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The card's second line: "Guard-Forward · 28 games".</summary>
    public string Caption { get; init; } = (Position.Length > 0 ? Position + " \u00b7 " : "") + GamesText(Games);

    internal static string GamesText(string games) => games == "1" ? "1 game" : $"{games} games";

    /// <summary>A roster's player, or a favourite with the season they last played.</summary>
    public static RosterItem From(RosterRow r, int teamId, string season)
    {
        var position = Core.Players.Positions.Name(r.Line?.Position);
        return new RosterItem(r.PlayerId, teamId, season, r.Name, position, r.Games.ToString(CultureInfo.InvariantCulture),
            r.Min, r.Pts, r.Reb, r.Ast, r.FgPct, r.Fg3Pct, r.PlusMinus, $"Add {r.Name} to Compare",
            $"{r.Name}{(position.Length > 0 ? ", " + position : "")}: {r.Games} games, {Core.Scores.PerformanceScore.SpokenAverage(r.Score)}, {r.Min} minutes, {r.Pts} points, {r.Reb} rebounds, {r.Ast} assists, " +
            $"field goals {r.FgPct}, threes {r.Fg3Pct}, plus-minus {r.PlusMinus}", r.Score ?? double.NaN);
    }

    /// <summary>A favourite player: the team, the position, and the games, or the season when it isn't the current one.</summary>
    public static RosterItem From(FavouritePlayer p, string currentSeason)
    {
        if (p.Averages is not { } averages)
            return new RosterItem(p.PlayerId, 0, "", p.Name, "", "0", "", "", "", "", "", "", "", "", $"{p.Name}: no regular season games yet", double.NaN)
                { Caption = "No regular season games yet" };
        var item = From(averages, p.TeamId, p.Season);
        var old = p.Season != currentSeason;
        return item with
        {
            Caption = string.Join(" \u00b7 ", new[] { p.TeamAbbr, item.Position, old ? p.Season : GamesText(item.Games) }.Where(s => s.Length > 0)),
            AutomationName = $"{p.TeamAbbr}, {(old ? p.Season + ", " : "")}{item.AutomationName}",
        };
    }

    /// <summary>"35.0 MIN · 50.7% FG · 28.6% 3PT · +2.1 +/−"; a percentage without a shot is left out.</summary>
    public string OtherText => string.Join(" \u00b7 ", new[] { $"{Min} MIN", Share(FgPct, "FG"), Share(Fg3Pct, "3PT"), $"{PlusMinus} +/\u2212" }.Where(s => s.Length > 0));

    private static string Share(string percent, string of) => percent.EndsWith('%') ? $"{percent} {of}" : "";

    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

/// <summary>An entry of the "Compare with…" picker.</summary>
public sealed record CompareTeamItem(TeamSeason Team)
{
    public override string ToString() => TeamNames.Display(Team);
}

public sealed partial class TeamPage : Page, IPageState
{
    private const string Missing = "—";
    private const int OverviewGames = 5; // in each of the overview's two schedule cards

    [Flags]
    private enum Parts
    {
        None = 0, State = 1, Header = 2, Seasons = 4, Compare = 8, Overview = 16, Schedule = 32, Splits = 64, Roster = 128, Calendar = 256, Shots = 512, Injuries = 1024,
        All = 2047,
    }

    private readonly ShellViewModel _shell;
    private readonly CompareViewModel _compare;
    private readonly Navigator _navigator;
    private readonly CompareNote _note;
    private readonly Core.Injuries.InjuryService _injuries;
    private TeamRef _team = new(0, null);
    private string? _requestedSeason; // the season last asked for; kept across sync refreshes
    private string? _restoredSeason; // a season Back/Forward asked for, checked once its load has finished
    private bool _syncingSeasons;
    private bool _resettingCompare;
    private Parts _dirty;
    private bool _renderQueued;
    private int _surfaceTeamId; // the team the surface is painted for; 0 when none
    private DateOnly? _restoredMonth; // the calendar month Back/Forward asked for, used by the first render with games
    private readonly ScrollRestore _scroll;
    private PlayerSort _rosterSort = PlayerSort.Default;
    private string _rosterView; // "Cards" or "List": the setting's, until this page's switch is used
    private bool _rosterPlayoffs; // what was picked; a season without playoffs shows the regular season
    private bool _syncingRoster;
    private bool _entered; // the page has come in
    private bool _restored; // Back or Forward, which are not animated
    private bool _filled; // a load has finished, so there is something to show
    // A load usually takes a tenth of a second. Saying so, or dimming the page, for that long is only a flicker.
    private readonly DispatcherTimer _slow = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private static readonly (string Key, string Label)[] RosterSorts =
    [
        ("SCORE", "Performance score"), ("PTS", "Points"), ("REB", "Rebounds"), ("AST", "Assists"), ("MIN", "Minutes"), ("GP", "Games"),
        ("FG%", "Field goal %"), ("3P%", "Three-point %"), ("PM", "Plus-minus"),
    ];

    public TeamViewModel ViewModel { get; }

    public TeamPage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so the subscription below dies with it.
        ViewModel = services.GetRequiredService<TeamViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _compare = services.GetRequiredService<CompareViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        _rosterView = services.GetRequiredService<AppSettings>().RosterView;
        _injuries = services.GetRequiredService<Core.Injuries.InjuryService>();
        InitializeComponent();
        foreach (var (key, label) in RosterSorts) RosterSortBox.Items.Add(new ComboBoxItem { Content = label, Tag = key });
        _scroll = new ScrollRestore(() => ContentScroll);
        Tabs.SelectedItem = OverviewTab; // not IsSelected in the XAML: the bar re-applies that on load, over a restored tab
        _note = new CompareNote(CompareBar);
        Calendar.RequestFlow = ViewModel.RequestFlow;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The page's own event, so it dies with the page. The theme has changed by the time it fires.
        ActualThemeChanged += (_, _) =>
        {
            RenderAccent();
            RenderStatCards();
        };

        // The shell outlives this page: listen for finished syncs only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
            _injuries.Changed -= OnInjuriesChanged;
            _injuries.Changed += OnInjuriesChanged;
            _ = _injuries.RefreshAsync(); // never faults
            if (!_entered && !_restored) Motion.Fade(Surface, 200);
            _entered = true;
            if (!ViewModel.Loading) _scroll.TryApply();
        };
        _slow.Tick += (_, _) =>
        {
            _slow.Stop();
            LoadingPanel.Visibility = Visible(ViewModel.Loading);
            if (ViewModel.Loading) ContentScroll.Opacity = 0.35;
        };
        Unloaded += (_, _) =>
        {
            _slow.Stop();
            _shell.SyncCompleted -= OnSyncCompleted;
            _injuries.Changed -= OnInjuriesChanged;
            _note.Stop();
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // A new page per navigation, and Navigator won't re-navigate to the same TeamRef, so each arrival loads its team.
        _team = e.Parameter as TeamRef ?? new TeamRef(0, null);
        _requestedSeason = _team.Season;
        // The team is known before its data is: show its colours now, so the page arrives tinted rather than tinting
        // a moment later. The load then repaints with the season it resolved (no second fade: same team).
        if (_team.TeamId != 0)
        {
            Surface.SetTeam(_team.TeamId, _team.Season ?? Pivot.Core.Seasons.Current(DateOnly.FromDateTime(DateTime.Now)));
            _surfaceTeamId = _team.TeamId;
        }
        Load(_team);
        RenderAll();
    }

    /// <summary>
    /// The season last asked for (the parameter's, or a later pick; null only when the page opened with no season and
    /// none was picked), the tab and the calendar's month.
    /// </summary>
    private sealed record State(string? Season, string? Tab, double Scroll, DateOnly? Month, PlayerSort RosterSort, string RosterView, bool RosterPlayoffs, ShotsView.Picks Shots, LineupsView.Picks Lineups);

    public object? SaveState() => new State(_requestedSeason, Tabs.SelectedItem?.Name, _scroll.Offset, Calendar.Month, _rosterSort, _rosterView, _rosterPlayoffs, Shots.Picked, LineupsPanel.Picked);

    /// <summary>Called after OnNavigatedTo has started loading the parameter's season, and before Loaded.</summary>
    public void RestoreState(object state)
    {
        _restored = true;
        if (state is not State s) return;
        _restoredMonth = s.Month;
        (_rosterSort, _rosterView, _rosterPlayoffs) = (s.RosterSort, s.RosterView, s.RosterPlayoffs); // the roster renders when its data arrives
        Shots.Picked = s.Shots; // before its tab shows and loads it
        LineupsPanel.Picked = s.Lineups;
        if (s.Tab is { } name && Tabs.Items.FirstOrDefault(i => i.Name == name) is { } tab) Tabs.SelectedItem = tab;
        if (s.Season is { } season && season != _requestedSeason)
        {
            // Replaces the parameter's load (the view model ignores the older result); checked when it finishes.
            _requestedSeason = season;
            _restoredSeason = season;
            Load(new TeamRef(_team.TeamId, season));
        }
        _scroll.Request(s.Scroll); // after the tab above (a tab change cancels it); applied once the data has rendered, see Flush
    }

    /// <summary>A restored season this team no longer has: go back to the season the page opened on.</summary>
    private void CheckRestoredSeason()
    {
        if (_restoredSeason is not { } season || ViewModel.Loading) return;
        _restoredSeason = null;
        var options = ViewModel.SeasonOptions;
        if (options.Count == 0 || options.Contains(season)) return;
        _requestedSeason = _team.Season;
        Load(_team);
    }

    private void Load(TeamRef team)
    {
        try { ViewModel.Load(team); }
        catch (Exception ex) { ShowError("Couldn't load the team", ex); }
    }

    /// <summary>Raised on the UI thread, when there is a new list.</summary>
    private void OnInjuriesChanged(object? sender, EventArgs e)
    {
        try { ViewModel.RefreshInjuries(); }
        catch (Exception ex) { App.Log(ex, "Reading the team's injuries failed"); }
    }

    /// <summary>Raised on the UI thread (ShellViewModel dispatches it). Keeps the season; the tab is untouched.</summary>
    private void OnSyncCompleted(object? sender, EventArgs e)
    {
        var season = _requestedSeason ?? (ViewModel.Season.Length > 0 ? ViewModel.Season : null);
        Load(new TeamRef(_team.TeamId, season));
    }

    // ---- View model → UI ----

    /// <summary>
    /// A load applies a dozen properties in one go; collect them and render each part once, after the batch.
    /// </summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var part = e.PropertyName switch
        {
            nameof(TeamViewModel.Loading) => Parts.State | Parts.Seasons,
            nameof(TeamViewModel.NotFound) or nameof(TeamViewModel.Message) => Parts.State,
            nameof(TeamViewModel.Title) or nameof(TeamViewModel.RecordText) or nameof(TeamViewModel.TeamId)
                or nameof(TeamViewModel.IsFavourite) => Parts.Header,
            nameof(TeamViewModel.Season) => Parts.Header | Parts.Seasons | Parts.Schedule | Parts.Shots,
            nameof(TeamViewModel.SeasonOptions) => Parts.Seasons,
            nameof(TeamViewModel.OtherTeams) => Parts.Compare,
            nameof(TeamViewModel.Record) or nameof(TeamViewModel.Trend) or nameof(TeamViewModel.Stats)
                or nameof(TeamViewModel.History) or nameof(TeamViewModel.Abbr) => Parts.Overview,
            nameof(TeamViewModel.Schedule) or nameof(TeamViewModel.Upcoming) => Parts.Schedule | Parts.Shots,
            nameof(TeamViewModel.Calendar) => Parts.Calendar,
            nameof(TeamViewModel.Splits) => Parts.Splits,
            nameof(TeamViewModel.Injuries) => Parts.Injuries | Parts.Roster,
            nameof(TeamViewModel.Roster) or nameof(TeamViewModel.Score)
                or nameof(TeamViewModel.PlayoffRoster) or nameof(TeamViewModel.PlayoffScore) => Parts.Roster,
            _ => Parts.None,
        };
        if (part == Parts.None) return;
        _dirty |= part;
        if (_renderQueued) return;
        _renderQueued = DispatcherQueue.TryEnqueue(Flush);
        if (!_renderQueued) Flush();
    }

    private void Flush()
    {
        _renderQueued = false;
        var dirty = _dirty;
        _dirty = Parts.None;
        Render(dirty);
        CheckRestoredSeason();
        if (!ViewModel.Loading) _scroll.TryApply();
    }

    private void RenderAll()
    {
        _dirty = Parts.None;
        Render(Parts.All);
    }

    private void Render(Parts parts)
    {
        if (parts.HasFlag(Parts.State)) RenderState();
        if (parts.HasFlag(Parts.Header)) RenderHeader();
        if (parts.HasFlag(Parts.Seasons)) RenderSeasons();
        if (parts.HasFlag(Parts.Compare)) RenderCompare();
        if (parts.HasFlag(Parts.Overview)) RenderOverview();
        if (parts.HasFlag(Parts.Schedule)) RenderSchedule();
        if (parts.HasFlag(Parts.Calendar)) RenderCalendar();
        if (parts.HasFlag(Parts.Splits)) RenderSplits();
        if (parts.HasFlag(Parts.Roster)) RenderRoster();
        if (parts.HasFlag(Parts.Injuries)) RenderInjuries();
        if (parts.HasFlag(Parts.Shots) && ViewModel is { Loading: false, TeamId: not 0 })
        {
            Shots.SetTeam(ViewModel.TeamId, ViewModel.Title, ViewModel.Season, ViewModel.Schedule.Select(g => g.SeasonType));
            LineupsPanel.SetTeam(ViewModel.TeamId, ViewModel.Season, ViewModel.Schedule.Select(g => g.SeasonType));
        }
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void RenderState()
    {
        var notFound = ViewModel.NotFound && !ViewModel.Loading;
        NotFoundPanel.Visibility = Visible(notFound);
        PagePanel.Visibility = Visible(!notFound);

        var message = ViewModel.Message;
        MessageBar.Title = message ?? "";
        MessageBar.IsOpen = !string.IsNullOrEmpty(message);
        // A message means there is nothing to show under the tabs (no games that season, or the load failed).
        var hasData = string.IsNullOrEmpty(message);
        Tabs.Visibility = Visible(hasData);
        ContentArea.Visibility = Visible(hasData || ViewModel.Loading);
        ContentScroll.Visibility = Visible(hasData);

        ContentScroll.IsHitTestVisible = !ViewModel.Loading;
        if (ViewModel.Loading)
        {
            if (!_slow.IsEnabled && LoadingPanel.Visibility == Visibility.Collapsed) _slow.Start();
        }
        else
        {
            _slow.Stop();
            LoadingPanel.Visibility = Visibility.Collapsed;
            ContentScroll.Opacity = 1;
            Fill();
        }
        RenderSurface();
    }

    /// <summary>The first load is in: bring the page in whole. Until then only the background shows, not a page of dashes.</summary>
    private void Fill()
    {
        if (_filled) return;
        _filled = true;
        PagePanel.Opacity = 1;
        PagePanel.IsHitTestVisible = true;
        if (!_restored) Motion.Enter(PageContent, durationMs: 280);
    }

    /// <summary>
    /// A reload of the team already shown (a season switch) keeps its surface until the load finishes and repaints it.
    /// The surface clears when a different team is loading, when the team is not found, or when no team header is known.
    /// A message for a known team keeps it, like the accent and logo.
    /// </summary>
    private void RenderSurface()
    {
        if (ViewModel.Loading)
        {
            if (_surfaceTeamId != _team.TeamId) ClearSurface();
            return;
        }
        if (!ViewModel.NotFound && ViewModel.TeamId != 0 && ViewModel.Title.Length > 0)
        {
            Surface.SetTeam(ViewModel.TeamId, ViewModel.Season);
            _surfaceTeamId = ViewModel.TeamId;
        }
        else ClearSurface();
    }

    private void ClearSurface()
    {
        Surface.Clear();
        _surfaceTeamId = 0;
    }

    private void RenderHeader()
    {
        TitleText.Text = ViewModel.Title;
        RecordLineText.Text = ViewModel.RecordText;
        RecordLineText.Visibility = Visible(ViewModel.RecordText.Length > 0);
        RenderAccent();
        RenderStar();
        RenderSurface();
    }

    private void RenderStar()
    {
        var favourite = ViewModel.IsFavourite;
        StarButton.Visibility = Visible(ViewModel.TeamId != 0 && ViewModel.Title.Length > 0);
        StarOutline.Visibility = Visible(!favourite);
        StarFilled.Visibility = Visible(favourite);
        var label = favourite ? "Remove from favourites" : "Add to favourites";
        ToolTipService.SetToolTip(StarButton, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(StarButton, label);
    }

    private void StarButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.ToggleFavourite();
            Motion.Pop(StarIcon);
        }
        catch (Exception ex) { ShowError("Couldn't change favourites", ex); }
    }

    private void RenderAccent()
    {
        TrendChart.Colors = TeamBrushes.ForCompare(new[] { (ViewModel.TeamId, ViewModel.Season) }, ActualTheme);
        var show = ViewModel.TeamId != 0 && ViewModel.Title.Length > 0;
        HeaderTile.Visibility = Visible(show);
        if (show)
        {
            HeaderTile.SetTeam(ViewModel.TeamId, ViewModel.Season);
            HeaderLogo.TeamId = ViewModel.TeamId;
            HeaderLogo.Season = ViewModel.Season;
            HeaderLogo.Abbreviation = ViewModel.Abbr;
        }
    }

    /// <summary>Puts the view model's season in the picker without the echo calling back into it.</summary>
    private void RenderSeasons()
    {
        // While a load runs the picker keeps what the user just chose; the load's result puts the season back in step.
        if (ViewModel.Loading) return;
        _syncingSeasons = true;
        try
        {
            var options = ViewModel.SeasonOptions;
            if (!ReferenceEquals(SeasonBox.ItemsSource, options)) SeasonBox.ItemsSource = options;
            SeasonBox.SelectedItem = options.Contains(ViewModel.Season) ? ViewModel.Season : null;
            SeasonBox.PlaceholderText = ViewModel.Season; // a season with no games for this team isn't in the list
            SeasonBox.Visibility = Visible(options.Count > 0);
        }
        finally { _syncingSeasons = false; }
    }

    private void RenderCompare()
    {
        _resettingCompare = true;
        try
        {
            var items = ViewModel.OtherTeams.Select(t => new CompareTeamItem(t)).ToList();
            CompareBox.ItemsSource = items;
            CompareBox.SelectedIndex = -1;
            CompareBox.Visibility = Visible(items.Count > 0);
        }
        finally { _resettingCompare = false; }
    }

    private void RenderOverview()
    {
        var r = ViewModel.Record;
        WinLossTile.Text = r == null ? Missing : WinLoss.Text(r.Wins, r.Losses);
        WinPctTile.Text = WinPct(r?.WinPct);
        HomeTile.Text = r?.Home ?? Missing;
        AwayTile.Text = r?.Away ?? Missing;
        LastTenTile.Text = r?.LastTen ?? Missing;
        RenderLastTenLabel();

        // Shown as 0–100: the chart prints values as they are, and ".63" ticks read badly.
        var trend = ViewModel.Trend.Select(p => (X: p.X, Y: p.Y * 100)).ToList();
        var name = ViewModel.Abbr.Length > 0 ? ViewModel.Abbr : ViewModel.Title;
        TrendChart.Series = trend.Count == 0 ? null : new[] { new Series(ViewModel.TeamId, name, trend) };
        TrendChart.Visibility = Visible(trend.Count > 0);
        NoTrendText.Visibility = Visible(trend.Count == 0);

        RenderStatCards();

        var history = TeamNames.MergeSpans(ViewModel.History);
        HistoryText.Text = history.Count > 1
            ? "Franchise: " + string.Join(" · ", history.Select(h => $"{TeamNames.Display(h.City, h.Name)} {h.FirstSeason} – {h.LastSeason}"))
            : "";
        HistoryText.Visibility = Visible(history.Count > 1);
    }

    private void RenderStatCards()
    {
        var brush = TeamBrushes.Visible(ViewModel.TeamId, ViewModel.Season, ActualTheme);
        var teams = ViewModel.Stats.Select(s => s.Of).DefaultIfEmpty(0).Max();
        StatsNote.Text = teams > 0 ? $"Place among {teams} teams" : "";
        StatsRepeater.ItemsSource = TeamStatGroups.Group(ViewModel.Stats)
            .Select(g => new TeamStatCard(g.Title, g.Rows.Select(r => new TeamStatItem(r.Label, r.Value, r.PlaceText, r.Rank, r.Standing, brush)).ToList()))
            .ToList();
    }

    private void RenderSchedule()
    {
        var latest = ViewModel.Schedule.OrderByDescending(g => g.Date).ThenByDescending(g => g.GameId, StringComparer.Ordinal)
            .Take(OverviewGames).Select(ScheduleItemOf).ToList();
        LatestList.ItemsSource = latest;
        LatestCard.Visibility = Visible(latest.Count > 0);
        LastTenChips.Record = ViewModel.Record?.LastTen ?? "";
        LastTenChips.Results = ViewModel.Schedule.Where(g => g.SeasonType == Pivot.Core.SeasonTypes.Regular && g.Result is "W" or "L")
            .OrderBy(g => g.Date).ThenBy(g => g.GameId, StringComparer.Ordinal).TakeLast(10).Select(g => g.Result == "W").ToList();

        var upcoming = ViewModel.Upcoming.Select(u =>
        {
            var date = u.Date.ToString("ddd d MMM", CultureInfo.InvariantCulture);
            return new UpcomingRowItem(u.GameId, date, $"{(u.IsHome ? "vs" : "@")} {u.OppAbbr}", u.StatusText, u.OppTeamId, u.OppAbbr,
                ViewModel.Season, $"{date}, {(u.IsHome ? "vs" : "at")} {u.OppAbbr}, {u.StatusText}");
        }).ToList();
        NextList.ItemsSource = upcoming.Take(OverviewGames).ToList();
        NextCard.Visibility = Visible(upcoming.Count > 0);
    }

    private void RenderCalendar()
    {
        var games = ViewModel.Calendar;
        Calendar.Visibility = Visible(games.Count > 0);
        NoScheduleText.Visibility = Visible(games.Count == 0);
        Calendar.Show(games, DateOnly.FromDateTime(DateTime.Now), games.Count > 0 ? _restoredMonth : null);
        if (games.Count > 0) _restoredMonth = null;
    }

    /// <summary>The calendar's weeks share the height left, so a month fits one screen (24 and 32: the card's and the page's padding).</summary>
    private void ContentScroll_SizeChanged(object sender, SizeChangedEventArgs e) => Calendar.SetRoom(e.NewSize.Height - 24 - 32 - 2);

    private void Calendar_GameClick(object? sender, string gameId) => _navigator.Go("Game", gameId);

    private ScheduleRowItem ScheduleItemOf(ScheduleItem g)
    {
        var date = g.Date.ToString("ddd d MMM", CultureInfo.InvariantCulture);
        var matchup = $"{(g.IsHome ? "vs" : "@")} {g.OppAbbr}";
        var tag = g.SeasonType switch { "Playoffs" => "Playoffs", "PlayIn" => "Play-In", Pivot.Core.SeasonTypes.Cup => "NBA Cup", _ => "" };
        var automation = $"{date}, {(g.IsHome ? "vs" : "at")} {g.OppAbbr}, {g.Result}" +
            (g.Score.Length > 0 ? $" {g.Score}" : "") + (tag.Length > 0 ? $", {tag}" : "");
        return new ScheduleRowItem(g.GameId, date, matchup, g.Result, g.Score, tag, Visible(tag.Length > 0),
            ViewModel.Season, automation, g.OppTeamId, g.OppAbbr);
    }

    private void RenderSplits()
    {
        var lines = new List<SplitLineItem>();
        string? group = null;
        foreach (var s in ViewModel.Splits)
        {
            if (s.Group != group)
            {
                group = s.Group;
                lines.Add(new SplitLineItem(s.Group, Visibility.Visible, Visibility.Collapsed, "", "", "", "", "", "", s.Group));
            }
            var wl = WinLoss.Text(s.Wins, s.Losses);
            string pct = WinPct(s.WinPct), pts = OneDecimal(s.Pts), opp = OneDecimal(s.OppPts), net = Signed(s.Net);
            lines.Add(new SplitLineItem("", Visibility.Collapsed, Visibility.Visible, s.Label, wl, pct, pts, opp, net,
                $"{s.Label}: {wl}, win percentage {pct}, {pts} points, {opp} opponent points, net {net}"));
        }
        SplitsList.ItemsSource = lines;
        SplitsList.Visibility = Visible(lines.Count > 0);
        NoSplitsText.Visibility = Visible(lines.Count == 0);
    }

    private void RenderInjuries()
    {
        InjuriesRepeater.ItemsSource = ViewModel.Injuries;
        InjuriesCard.Visibility = Visible(ViewModel.Injuries.Count > 0);
    }

    private void RenderRoster()
    {
        var injuries = ViewModel.Injuries.Where(i => i.PlayerId > 0).ToDictionary(i => i.PlayerId);
        var both = ViewModel.PlayoffRoster.Count > 0;
        var (roster, teamScore) = both && _rosterPlayoffs ? (ViewModel.PlayoffRoster, ViewModel.PlayoffScore) : (ViewModel.Roster, ViewModel.Score);
        var items = _rosterSort.Order(roster).Select(r => RosterItem.From(r, ViewModel.TeamId, ViewModel.Season) with { Injury = injuries.GetValueOrDefault(r.PlayerId) }).ToList();
        foreach (var heading in RosterHeader.Children.OfType<Button>())
            if (heading.Tag is string key) SortHeading.Fill(heading, _rosterSort, key, key == "PM" ? "+/\u2212" : key);
        var cards = _rosterView != "List";
        _syncingRoster = true;
        RosterSeasonBar.Visibility = Visible(both);
        RosterHeading.Text = both ? "Per game" : "Regular season, per game";
        RosterSeasonBar.SelectedItem = both && _rosterPlayoffs ? RosterPlayoffs : RosterRegular;
        RosterViewBar.SelectedItem = RosterViewBar.Items.First(i => (string)i.Tag == (cards ? "Cards" : "List"));
        RosterSortBox.SelectedItem = RosterSortBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _rosterSort.Key);
        _syncingRoster = false;
        // Only the view on screen has the players.
        RosterCards.ItemsSource = cards ? items : null;
        RosterList.ItemsSource = cards ? null : items;
        RosterSortBox.Visibility = RosterCards.Visibility = Visible(cards && items.Count > 0);
        RosterTable.Visibility = Visible(!cards && items.Count > 0);
        RosterViewBar.Visibility = Visible(items.Count > 0);
        NoRosterText.Visibility = Visible(items.Count == 0);

        TeamScoreCard.Visibility = Visible(teamScore is not null);
        if (teamScore is not { } score) return;
        TeamScoreBadge.Score = score.Score;
        TeamScoreRank.Text = score.RankText;
        TeamScoreText.Text = score.Explain(roster.Where(r => r.Games < score.MinGames).Select(r => r.Name).ToList());
    }

    private void RosterSeasonBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncingRoster || sender.SelectedItem is null) return;
        _rosterPlayoffs = sender.SelectedItem == RosterPlayoffs;
        RenderRoster();
    }

    private void RosterSort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        _rosterSort = _rosterSort.By(key);
        RenderRoster();
    }

    private void RosterSortBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingRoster || RosterSortBox.SelectedItem is not ComboBoxItem { Tag: string key }) return;
        _rosterSort = new PlayerSort(key, true);
        RenderRoster();
    }

    /// <summary>For this visit; the Settings page has the view a roster opens in.</summary>
    private void RosterViewBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncingRoster || sender.SelectedItem?.Tag is not string view || view == _rosterView) return;
        _rosterView = view;
        if (view == "Cards") _rosterSort = _rosterSort with { Descending = true }; // the picker has no other direction
        RenderRoster();
    }

    /// <summary>".634", "1.000"; "—" when there are no games.</summary>
    private static string WinPct(double? v) => v is { } p ? p.ToString(".000", CultureInfo.InvariantCulture) : Missing;

    private static string OneDecimal(double? v) => v is { } x ? x.ToString("0.0", CultureInfo.InvariantCulture) : Missing;

    /// <summary>"+4.2", "−1.3" (U+2212), "0.0"; "—" when there are no games.</summary>
    private static string Signed(double? v)
    {
        if (v is not { } x) return Missing;
        var r = Math.Round(x, 1, MidpointRounding.AwayFromZero);
        return r > 0 ? "+" + r.ToString("0.0", CultureInfo.InvariantCulture)
            : r < 0 ? "\u2212" + (-r).ToString("0.0", CultureInfo.InvariantCulture)
            : "0.0";
    }

    // ---- UI → view model and navigation ----

    /// <summary>Shows one panel; the others keep their data, so switching tabs rebuilds nothing.</summary>
    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (OverviewPanel == null) return; // the initial selection, while the XAML is still loading: defaults match it
        _scroll.Cancel(); // a different tab is a different content height; RestoreState sets its tab before requesting the offset
        var selected = sender.SelectedItem;
        OverviewPanel.Visibility = Visible(selected == OverviewTab || selected == null);
        SchedulePanel.Visibility = Visible(selected == ScheduleTab);
        SplitsPanel.Visibility = Visible(selected == SplitsTab);
        RosterPanel.Visibility = Visible(selected == RosterTab);
        ShotsPanel.Visibility = Visible(selected == ShotsTab);
        LineupsPanel.Visibility = Visible(selected == LineupsTab);
        if (selected == LineupsTab) LineupsPanel.Start();
        if (selected == ShotsTab) Shots.Start();
        if (IsLoaded) Motion.Enter(new FrameworkElement[] { OverviewPanel, SchedulePanel, SplitsPanel, RosterPanel, LineupsPanel, ShotsPanel }.First(p => p.Visibility == Visibility.Visible));
    }

    private void SeasonBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSeasons || SeasonBox.SelectedItem is not string season) return;
        if (season == ViewModel.Season && !ViewModel.Loading) return; // already showing it
        _scroll.Cancel();
        _requestedSeason = season;
        _restoredSeason = null; // the user's own pick replaces a restored one
        try { ViewModel.SelectSeason(season); }
        catch (Exception ex) { ShowError("Couldn't load that season", ex); }
    }

    private void CompareBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_resettingCompare || CompareBox.SelectedItem is not CompareTeamItem item) return;
        if (ViewModel.TeamId != 0 && ViewModel.Season.Length > 0)
            _navigator.Go("TeamCompare", new TeamPair(ViewModel.TeamId, item.Team.TeamId, ViewModel.Season));
        // Reset after the selection change has finished, so the picker shows "Compare with…" again.
        DispatcherQueue.TryEnqueue(() =>
        {
            _resettingCompare = true;
            try { CompareBox.SelectedIndex = -1; }
            finally { _resettingCompare = false; }
        });
    }

    private void ScheduleList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ScheduleRowItem { GameId.Length: > 0 } game) _navigator.Go("Game", game.GameId);
    }

    private void UpcomingList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is UpcomingRowItem { GameId.Length: > 0 } game) _navigator.Go("Game", game.GameId);
    }

    /// <summary>The horizontal scroller measures its content with infinite width, which would make each row size its
    /// "*" name column on its own; a viewport-wide list keeps the columns aligned (MinWidth keeps them whole).</summary>
    /// <summary>In a narrow window the star and pickers go under the name, and the roster's sort and switch under its heading.</summary>
    private void RenderLastTenLabel() =>
        LastTenLabel.Text = ViewModel.Record is { } r && LastTenChips.Visibility == Visibility.Visible ? $"Last 10 \u00b7 {r.LastTen}" : "Last 10";

    private void Header_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        LastTenChips.Visibility = Visible(e.NewSize.Width >= 880);
        LastTenTile.Visibility = Visible(e.NewSize.Width < 880);
        Figures.ColumnDefinitions[4].Width = new GridLength(e.NewSize.Width < 600 ? 1 : 2, GridUnitType.Star);
        foreach (var figure in Figures.Children.OfType<Border>()) figure.Padding = new Thickness(e.NewSize.Width < 600 ? 10 : 16, 2, e.NewSize.Width < 600 ? 4 : 16, 2);
        RenderLastTenLabel();

        var narrow = e.NewSize.Width < 700;
        Grid.SetRow(HeaderTools, narrow ? 1 : 0);
        Grid.SetColumn(HeaderTools, narrow ? 0 : 2);
        Grid.SetColumnSpan(HeaderTools, narrow ? 3 : 1);
        HeaderTools.Margin = new Thickness(0, narrow ? 8 : 0, 0, 0);
        CompareBox.MinWidth = narrow ? 160 : 200;

        Grid.SetColumnSpan(RosterHeadings, narrow ? 3 : 1);
        Grid.SetRow(RosterSortBox, narrow ? 1 : 0);
        Grid.SetRow(RosterViewBar, narrow ? 1 : 0);
    }

    private void RosterScroll_SizeChanged(object sender, SizeChangedEventArgs e) => RosterList.Width = e.NewSize.Width;

    private void RosterList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RosterItem { PlayerId: not 0 } p) _navigator.Go("Player", p.PlayerId);
    }

    private void RosterCard_Open(object sender, RoutedEventArgs e)
    {
        if (sender is RosterCard { Player: { PlayerId: not 0 } p }) _navigator.Go("Player", p.PlayerId);
    }

    private void AddToCompare_Click(object sender, RoutedEventArgs e)
    {
        var item = sender is RosterCard card ? card.Player : (sender as FrameworkElement)?.DataContext as RosterItem;
        if (item is null || item.PlayerId == 0) return;
        string note;
        try { note = CompareNote.Add(_compare, item.PlayerId, item.Name); }
        catch (Exception ex)
        {
            ShowError("Couldn't add the player to Compare", ex);
            return;
        }
        _note.Show(note);
    }

    private void ShowError(string title, Exception ex)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
