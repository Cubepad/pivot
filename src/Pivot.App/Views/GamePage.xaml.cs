using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Layout;
using Pivot.Core.Live;
using Pivot.Core.Players;
using Pivot.Core.Scores;
using Pivot.Core.Shots;
using Pivot.Core.Stats;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;
using Windows.UI.Text;

namespace Pivot.App.Views;

/// <summary>
/// One line of a team's box score list: a player or the totals. <see cref="StarterMark"/> is a starter's position after the
/// name, like "  G"; empty for the bench.
/// </summary>
public sealed record BoxLineItem(
    int PlayerId, string Name, string StarterMark, string Min, string Pts, string Reb, string Ast, string Stl, string Blk,
    string Tov, string Pf, string Fg, string Fg3, string Ft, string Ts, string PlusMinus,
    Visibility LinkVisibility, Visibility PlainNameVisibility, FontWeight Weight, Thickness Border, Brush RowBorderBrush,
    string OpenLabel, string AddLabel, string AutomationName, string NameTip = "", Visibility MoreVisibility = Visibility.Collapsed,
    string GameId = "", double Score = double.NaN, BoxLook? Look = null, string ShownName = "", bool OnCourt = false)
{
    public BoxLook Look { get; } = Look ?? BoxLook.Roomy;

    public Visibility OnCourtVisibility => OnCourt ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>For a player who isn't a link.</summary>
    public Visibility PlainOnCourtVisibility => OnCourt ? PlainNameVisibility : Visibility.Collapsed;

    public Visibility ButtonsVisibility => Look.Compact ? Visibility.Collapsed : LinkVisibility;

    public Visibility MenuVisibility => Look.Compact ? LinkVisibility : Visibility.Collapsed;

    public Thickness SaveMargin => new(Look.Compact ? 0 : 6, 0, 0, 0);

    public string MenuLabel => $"More for {Name}";

    public string ScoreKey => $"box {PlayerId}";

    public string SaveSubject => $"{Name}'s performance";

    public string PopOutLabel => $"Open {Name} in a mini window";

    /// <summary>A performance is there to save once the game is over: a live one comes without the game's id.</summary>
    public Visibility SaveVisibility => GameId.Length > 0 ? LinkVisibility : Visibility.Collapsed;

    /// <summary>In a game that is on the fouls always show.</summary>
    public Visibility FoulsVisibility => GameId.Length > 0 ? MoreVisibility : Visibility.Visible;

    /// <summary>The totals stand out; a player who can't be opened looks like the others.</summary>
    public double PlainNameSize => PlayerId == 0 ? 16 : 14;
}

/// <summary>One team's box score card. <see cref="Accent"/> is the team's game colour; <see cref="Band"/> its tinted header band.</summary>
public sealed record BoxTeamItem(
    int TeamId, string Season, string Abbr, string Title, string OpenLabel, Brush Accent, Brush Band, IReadOnlyList<BoxLineItem> Lines,
    Visibility MoreVisibility, double MinWidth, Visibility FoulsVisibility, BoxLook Look);

/// <summary>The sizes of a roomy or a compact box score (<see cref="BoxScoreFit"/>). The header and the rows share them.</summary>
public sealed record BoxLook(BoxScoreFit Fit, bool Saves)
{
    public static readonly BoxLook Roomy = new(default, true);

    public bool Compact => Fit.Compact;

    public double MinName => BoxScoreFit.NameOf(Compact, Saves);

    public IReadOnlyList<double> Widths => BoxScoreFit.ColumnsOf(Compact);

    public double NumberSize => Compact ? 14 : 16;

    public Visibility Minutes => Shown(BoxHidden.Minutes);

    public Visibility Threes => Shown(BoxHidden.Threes);

    public Visibility PlusMinus => Shown(BoxHidden.PlusMinus);

    private Visibility Shown(BoxHidden column) => Fit.Hidden.HasFlag(column) ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>One of a team's top scorers.</summary>
public sealed record LeaderItem(int PlayerId, string Name, string Pts, string Reb, string Ast, string OpenLabel, string AutomationName, string GameId, double Score)
{
    public string ScoreKey => $"top {PlayerId}";

    public string SaveSubject => $"{Name}'s performance";

    public string PopOutLabel => $"Open {Name} in a mini window";
    public Visibility SaveVisibility => GameId.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>Early in a game that is on nobody has a score yet.</summary>
    public Visibility ScoreVisibility => double.IsNaN(Score) ? SaveVisibility : Visibility.Visible;
}

/// <summary>A line of the plays list. <see cref="Score"/> is the score after a basket, the away team's first; empty for other plays.</summary>
/// <param name="Play">The play itself.</param>
public sealed record PlayItem(GamePlay Play, int TeamId, string Season, string Abbr, string Score)
{
    public string When => Play.When;
    public string Text => Play.Text;
    /// <summary>A shot is a link to its place on the Shots tab.</summary>
    public Visibility ShotVisibility => PlayShots.IsShot(Play) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TextVisibility => PlayShots.IsShot(Play) ? Visibility.Collapsed : Visibility.Visible;
    public string ShotLabel => Text + ", show on the shot chart";
    public Visibility LogoVisibility => TeamId != 0 ? Visibility.Visible : Visibility.Collapsed;

    public string Spoken => $"{When}{(Abbr.Length > 0 ? $", {Abbr}" : "")}: {Text}{(Score.Length > 0 ? $", {Score}" : "")}";
}

/// <summary>A team's top scorers.</summary>
public sealed record LeadersItem(int TeamId, string Season, string Abbr, string Title, IReadOnlyList<LeaderItem> Players);

public sealed partial class GamePage : Page, IPageState
{
    // Everything on the overview except the chart: header, tabs, quarter scores, the chart card's text and the gaps.
    private const double OverviewWithoutChart = 535;
    private const double LabelHeight = 40;
    private const double ArenaHeight = 30;

    private readonly CompareViewModel _compare;
    private readonly Navigator _navigator;
    private readonly ShellViewModel _shell;
    private readonly LiveScores _live;
    private readonly CompareNote _note;
    private readonly MiniPlayers _minis;
    private readonly Core.Injuries.InjuryService _injuries;
    private readonly ScrollRestore _scroll;
    private readonly SlimHeader _slim;
    private PlayerSort _sort = PlayerSort.Default; // both teams' tables

    public GameViewModel ViewModel { get; }

    public GamePage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so the subscription below dies with it.
        ViewModel = services.GetRequiredService<GameViewModel>();
        _compare = services.GetRequiredService<CompareViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _live = services.GetRequiredService<LiveScores>();
        _gameShots = new GameShots(services.GetRequiredService<ShotChartService>());
        _minis = services.GetRequiredService<MiniPlayers>();
        _injuries = services.GetRequiredService<Core.Injuries.InjuryService>();
        InitializeComponent();
        (AwayShare.Make, HomeShare.Make) = (() => ShotsPicture(home: false), () => ShotsPicture(home: true));
        _scroll = new ScrollRestore(() => ContentScroll);
        PlaysKind.SelectedItem = AllPlays;
        _slim = new SlimHeader(ContentScroll, ContentColumn, HeaderCard, Tabs, SlimBar, SlimTabs); // before a tab is picked, which uses it
        Tabs.SelectedItem = OverviewTab; // not IsSelected in the XAML: the bar re-applies that on load, over a restored tab
        _note = new CompareNote(CompareBar);
        _follow = DispatcherQueue.CreateTimer();
        _follow.Interval = LiveBoxFeed.Interval;
        // The shell and the live scores outlive this page: listen to them only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
            _live.Changed -= OnLiveChanged;
            _live.Changed += OnLiveChanged;
            _injuries.Changed -= OnInjuriesChanged;
            _injuries.Changed += OnInjuriesChanged;
            ViewModel.ShowLive();
            if (ViewModel.Game is { } game && !GameStatusText.Played(game)) _ = _injuries.RefreshAsync(); // never faults
            Follow();
            _follow.Tick -= OnFollowTick;
            _follow.Tick += OnFollowTick;
            _follow.Start();
            if (!_entered && !_restored)
            {
                Motion.Fade(Surface, 200);
                Motion.Enter(ContentScroll, durationMs: 280);
            }
            _entered = true;
            _shownSince ??= DateTimeOffset.UtcNow;
            if (!ViewModel.FlowLoading) _scroll.TryApply();
        };
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Unloaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted;
            _live.Changed -= OnLiveChanged;
            _injuries.Changed -= OnInjuriesChanged;
            _follow.Stop();
            _follow.Tick -= OnFollowTick; // the timer would keep the page in memory
            _note.Stop();
        };
        MoreButton.IsChecked = services.GetRequiredService<AppSettings>().FullBoxScores;
        // The bands and accents are built for one theme: build them again when it changes.
        ActualThemeChanged += (_, _) =>
        {
            RenderBox();
            RenderTeamStats();
            RenderPreview();
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // A new page per navigation, and Navigator won't re-navigate to the same id, so each arrival loads its game.
        try
        {
            if (e.Parameter is GameShot at)
            {
                (_shot, _aiming) = (at.Shot, true);
                Tabs.SelectedItem = ShotsTab;
            }
            ViewModel.Load(e.Parameter as string ?? (e.Parameter as GameShot)?.GameId ?? "");
        }
        catch (Exception ex)
        {
            ShowError("Couldn't load the game", ex);
        }
        RenderAll();
    }

    private bool _entered; // the page has come in
    private bool _restored; // Back or Forward, which are not animated

    private sealed record State(string? Tab, bool More, PlayerSort Sort, double Scroll, PlayFilter Plays, bool Chance);

    public object? SaveState() => new State(Tabs.SelectedItem?.Name, MoreButton.IsChecked == true, _sort, _scroll.Offset, _playFilter, FlowKind.SelectedItem == ChanceKind);

    /// <summary>Called after OnNavigatedTo has rendered the game, and before Loaded.</summary>
    public void RestoreState(object state)
    {
        _restored = true;
        if (state is not State s) return;
        _sort = s.Sort;
        _playFilter = s.Plays;
        PlaysKind.SelectedItem = _playFilter.ScoringOnly ? ScoringPlays : AllPlays;
        RenderPlays();
        FlowKind.SelectedItem = s.Chance ? ChanceKind : ScoreKind;
        MoreButton.IsChecked = s.More;
        RenderBox();
        if (Tabs.Items.FirstOrDefault(i => i.Name == s.Tab) is { } tab) Tabs.SelectedItem = tab;
        _scroll.Request(s.Scroll);
    }

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _follow;

    private void OnFollowTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) => Follow();

    /// <summary>The box score of a game that is on, only while the window can be seen.</summary>
    private void Follow()
    {
        if (XamlRoot is { IsHostVisible: true }) _ = FollowNow();

        async Task FollowNow()
        {
            try { await ViewModel.FollowAsync(); }
            catch (Exception ex) { App.Log(ex, "Showing the live box score failed"); }
        }
    }

    private void OnInjuriesChanged(object? sender, EventArgs e) => ViewModel.RefreshPreview();

    private void OnLiveChanged(object? sender, EventArgs e)
    {
        ViewModel.ShowLive();
        if (ViewModel.Teams.Count == 0) Follow(); // the game has just started
    }

    /// <summary>A game that was live may have its result now.</summary>
    private void OnSyncCompleted(object? sender, EventArgs e)
    {
        try { ViewModel.Refresh(); }
        catch (Exception ex) { ShowError("Couldn't refresh the game", ex); }
    }

    // ---- View model → UI ----

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GameViewModel.Game):
            case nameof(GameViewModel.NotFound):
            case nameof(GameViewModel.Live):
            case nameof(GameViewModel.SubText):
            case nameof(GameViewModel.LabelText):
            case nameof(GameViewModel.Arena):
                RenderHeader();
                break;
            case nameof(GameViewModel.Preview):
                RenderPreview();
                RenderTabs();
                break;
            case nameof(GameViewModel.Tv):
                RenderTv();
                break;
            case nameof(GameViewModel.LiveNote):
            case nameof(GameViewModel.LiveIsStale):
                RenderHeader();
                LiveNoteText.Text = ViewModel.LiveNote;
                LiveNoteText.Visibility = Visible(ViewModel.LiveNote.Length > 0);
                break;
            case nameof(GameViewModel.Summary):
                RenderLineScore();
                RenderFlow();
                break;
            case nameof(GameViewModel.FlowLoading):
                RenderTabs();
                RenderFlow();
                break;
            case nameof(GameViewModel.Flow):
            case nameof(GameViewModel.FlowMessage):
            case nameof(GameViewModel.RunLabels):
            case nameof(GameViewModel.Chances):
                RenderFlow();
                break;
            case nameof(GameViewModel.Stints):
            case nameof(GameViewModel.StintsLoading):
                RenderRotations();
                break;
            case nameof(GameViewModel.Plays):
            case nameof(GameViewModel.PlaysLoading):
            case nameof(GameViewModel.PlaysMessage):
                RenderPlays();
                break;
            case nameof(GameViewModel.TopPlayers):
                RenderLeaders();
                break;
            case nameof(GameViewModel.TeamStats):
                RenderTeamStats();
                break;
            case nameof(GameViewModel.Teams):
                RenderBox();
                RenderRotations();
                RenderPlays(); // the players to pick from
                RenderTabs();
                if (IsLoaded) _scroll.TryApply(); // the last thing a load renders
                break;
        }
    }

    private void RenderAll()
    {
        RenderHeader();
        RenderPreview();
        RenderTv();
        RenderLineScore();
        RenderFlow();
        RenderLeaders();
        RenderTeamStats();
        RenderRotations();
        RenderPlays();
        RenderBox();
        RenderTabs();
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>In a narrow window the score and the logos are smaller, so the teams' names keep room beside them.</summary>
    private void HeaderTeams_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 480;
        HeaderTeams.ColumnSpacing = HeaderScores.Spacing = narrow ? 8 : 16;
        AwayLogo.Size = HomeLogo.Size = narrow ? 48 : 64;
        SaveGameToggle.ShowLabel = !narrow;
        AwayPlus.Margin = HomePlus.Margin = new Thickness(0, 0, 0, narrow ? -14 : -6); // under the digits, whose line is lower when they are small
        foreach (var text in new[] { AwayScoreText, SeparatorText, HomeScoreText })
        {
            if (narrow) text.FontSize = 36;
            else text.ClearValue(TextBlock.FontSizeProperty);
        }
    }

    private ScoreCard? _seen; // the score as last shown
    private DateTimeOffset? _shownSince;

    /// <summary>A basket: the new score takes the old one's place, as on a scoreboard, with what was scored under it for a moment.</summary>
    private void ShowGained(string awayWas, string homeWas)
    {
        var card = ScoreCard.From(ViewModel);
        var (away, home) = card?.Gained(_seen) ?? default;
        _seen = card;
        // Just opened, the box score may be a basket ahead of the scoreboard: that isn't news.
        if (_shownSince is not { } since || DateTimeOffset.UtcNow - since < TimeSpan.FromSeconds(5)) return;
        Tell(away, awayWas, AwayScoreBefore, AwayScoreText, AwayPlus, SlimAwayBefore, SlimAwayScore);
        Tell(home, homeWas, HomeScoreBefore, HomeScoreText, HomePlus, SlimHomeBefore, SlimHomeScore);

        static void Tell(int gained, string was, TextBlock before, TextBlock score, TextBlock plus, TextBlock slimBefore, TextBlock slimScore)
        {
            if (gained == 0) return;
            (before.Text, before.Style, before.FontSize) = (was, score.Style, score.FontSize);
            Motion.Roll(before, score, (float)score.FontSize * 0.8f);
            if (slimScore.Opacity == 1) // the loser's is paler, which the animation would undo
            {
                (slimBefore.Text, slimBefore.FontWeight) = (was, slimScore.FontWeight);
                Motion.Roll(slimBefore, slimScore, 18);
            }
            if (gained < 0) // a correction
            {
                Motion.EndGlow(plus, 0);
                return;
            }
            plus.Text = $"+{gained}";
            Motion.Glow(plus, 1, delayMs: 220); // once the new score has passed there
            Motion.Rise(plus, delayMs: 220);
        }
    }

    private void RenderHeader()
    {
        var game = ViewModel.Game;
        NotFoundPanel.Visibility = Visible(ViewModel.NotFound);
        ContentPanel.Visibility = Visible(game != null);
        if (game == null || ViewModel.NotFound)
        {
            Surface.Clear();
            HeaderSurface.Clear();
            SlimSurface.Clear();
            if (game == null) return;
        }
        else
        {
            Surface.SetGame(game.HomeTeamId, game.AwayTeamId, game.Season);
            HeaderSurface.SetGame(game.HomeTeamId, game.AwayTeamId, game.Season);
            SlimSurface.SetGame(game.HomeTeamId, game.AwayTeamId, game.Season);
        }

        var (awayWas, homeWas) = (AwayScoreText.Text, HomeScoreText.Text);
        SaveGameToggle.GameId = game.GameId;
        var live = ViewModel.Live; // only for a game without a result
        PopOut.GameId = game.GameId;
        PopOut.Visibility = Visible(ScorePopups.CanFollow(game, live, DateTimeOffset.UtcNow));
        var (awayPts, homePts) = (game.AwayPts ?? live?.AwayPts, game.HomePts ?? live?.HomePts);
        var final = game.HomePts != null && game.AwayPts != null || live is { IsFinal: true };
        SlimLiveDot.Visibility = LiveDot.Visibility = Visible(live is { IsFinal: false } && !ViewModel.LiveIsStale);
        foreach (var logo in new[] { AwayLogo, SlimAwayLogo, AwayStatsLogo }) (logo.TeamId, logo.Season, logo.Abbreviation) = (game.AwayTeamId, game.Season, game.AwayAbbr);
        foreach (var logo in new[] { HomeLogo, SlimHomeLogo, HomeStatsLogo }) (logo.TeamId, logo.Season, logo.Abbreviation) = (game.HomeTeamId, game.Season, game.HomeAbbr);
        AwayNameText.Text = game.AwayName;
        AwayScoreText.Text = awayPts?.ToString(CultureInfo.InvariantCulture) ?? "";
        HomeNameText.Text = game.HomeName;
        AutomationProperties.SetName(AwayNameLink, $"{game.AwayName}, team page");
        AutomationProperties.SetName(HomeNameLink, $"{game.HomeName}, team page");
        HomeScoreText.Text = homePts?.ToString(CultureInfo.InvariantCulture) ?? "";
        SeparatorText.Text = "–";
        // As on the game card: the winner's score and name are primary and SemiBold, the loser's secondary and Normal.
        GameSide? winner = !final || homePts == awayPts ? null : homePts > awayPts ? GameSide.Home : GameSide.Away;
        AwayScoreText.Style = (Style)Resources[winner == GameSide.Home ? "HeaderLoserScoreStyle" : "HeaderScoreStyle"];
        HomeScoreText.Style = (Style)Resources[winner == GameSide.Away ? "HeaderLoserScoreStyle" : "HeaderScoreStyle"];
        AwayNameText.Style = (Style)Resources[winner == GameSide.Home ? "LoserNameStyle" : "WinnerNameStyle"];
        HomeNameText.Style = (Style)Resources[winner == GameSide.Away ? "LoserNameStyle" : "WinnerNameStyle"];
        (SlimAwayAbbr.Text, SlimAwayScore.Text, SlimHomeScore.Text, SlimHomeAbbr.Text) = (game.AwayAbbr, AwayScoreText.Text, HomeScoreText.Text, game.HomeAbbr);
        foreach (var (text, lost) in new[] { (SlimAwayScore, winner == GameSide.Home), (SlimHomeScore, winner == GameSide.Away) })
        {
            text.FontWeight = lost ? FontWeights.Normal : FontWeights.SemiBold;
            text.Opacity = lost ? 0.7 : 1;
        }
        ShowGained(awayWas, homeWas);
        SlimStatus.Text = ViewModel.Status;
        SubTextBlock.Text = ViewModel.SubText;
        ArenaTextBlock.Text = ViewModel.Arena;
        ArenaPanel.Visibility = Visible(ViewModel.Arena.Length > 0);
        LabelTextBlock.Text = ViewModel.LabelText;
        LabelTextBlock.Visibility = Visible(ViewModel.LabelText.Length > 0);
        FitChart();
    }

    private void RenderPreview()
    {
        if (ViewModel.Game is not { } game || ViewModel.Preview is not { } preview) return;
        Matchup.Show(preview, game, ActualTheme);
    }

    private void RenderTv()
    {
        TvText.Text = ViewModel.Tv;
        AutomationProperties.SetName(TvPanel, $"On TV in the US: {ViewModel.Tv}");
        TvPanel.Visibility = Visible(ViewModel.Tv.Length > 0);
    }

    private void RenderLineScore()
    {
        var game = ViewModel.Game;
        var line = ViewModel.Summary?.LineScore;
        var show = game != null && line is { PeriodLabels.Count: > 0 };
        LineScoreCard.Visibility = Visible(show);
        if (show) // the plays of a game that is on can be a basket behind its score: the total is the quarters'
            LineScore.Show(new LineScoreTeam(game!.AwayTeamId, game.AwayAbbr, game.AwayName, game.AwayPts ?? line!.Away.Sum()),
                new LineScoreTeam(game.HomeTeamId, game.HomeAbbr, game.HomeName, game.HomePts ?? line!.Home.Sum()), game.Season, line!);
    }

    private void RenderTeamStats()
    {
        var stats = ViewModel.TeamStats;
        TeamStatsCard.Visibility = Visible(ViewModel.Game != null && stats.Count > 0);
        if (ViewModel.Game is not { } game || stats.Count == 0) return;
        (AwayStatsText.Text, HomeStatsText.Text) = (game.AwayAbbr, game.HomeAbbr);
        var (home, away) = TeamBrushes.ForGame(game.HomeTeamId, game.AwayTeamId, game.Season, ActualTheme);
        CompareSide Side(GameTeamStat s, GameSide side)
        {
            var (team, text, note, bar, brush) = side == GameSide.Away ? (game.AwayName, s.Away, s.AwayNote, s.AwayBar, away) : (game.HomeName, s.Home, s.HomeNote, s.HomeBar, home);
            var spoken = $"{team} {s.Label.ToLowerInvariant()}: {text}{(note.Length > 0 ? $", {note}" : "")}{(s.Better == side ? ", better" : "")}";
            return new CompareSide(text, spoken, brush, s.Better == side, s.Better is null, note, note.Length > 0 ? null : bar);
        }
        TeamStatsRepeater.ItemsSource = stats.Select(s => new CompareRowItem(s.Label, new[] { Side(s, GameSide.Away), Side(s, GameSide.Home) })).ToList();
    }

    /// <summary>The narrower the window, the less there is beside the score and the tabs.</summary>
    private void SlimBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        SlimStatusPanel.Visibility = Visible(e.NewSize.Width >= 720);
        SlimAwayAbbr.Visibility = SlimHomeAbbr.Visibility = Visible(e.NewSize.Width >= 600);
        var tight = e.NewSize.Width < 500; // the last tab would be cut off
        (SlimRow.Spacing, SlimScores.Spacing) = tight ? (8, 4) : (24, 8);
        SlimAwayLogo.Size = SlimHomeLogo.Size = tight ? 20 : 32;
    }

    private void RenderLeaders()
    {
        var game = ViewModel.Game;
        var teams = game == null || ViewModel.TopPlayers.Count < 2 ? []
            : new[]
            {
                Leaders(SaveId(game), game.AwayTeamId, game.AwayAbbr, game.AwayName, game.Season, ViewModel.TopPlayers[0]),
                Leaders(SaveId(game), game.HomeTeamId, game.HomeAbbr, game.HomeName, game.Season, ViewModel.TopPlayers[1]),
            }.Where(t => t.Players.Count > 0).ToArray();
        LeadersRepeater.ItemsSource = teams;
        LeadersCard.Visibility = Visible(teams.Length > 0);
    }

    /// <summary>The game's id once a performance in it can be saved.</summary>
    private static string SaveId(GameSummary? game) => game != null && GameStatusText.Played(game) ? game.GameId : "";

    private static LeadersItem Leaders(string gameId, int teamId, string abbr, string name, string season, IReadOnlyList<TopPlayer> players) =>
        new(teamId, season, abbr, string.IsNullOrEmpty(name) ? abbr : name, players.Select(p => new LeaderItem(p.PlayerId, p.Name,
            p.Pts.ToString(CultureInfo.InvariantCulture), StatFormat.Count(p.Reb), StatFormat.Count(p.Ast),
            $"Open {p.Name}", $"{p.Name}: {PerformanceScore.Spoken(p.Score)}, {p.Pts} points{StatFormat.Spoken(p.Reb, "rebounds")}{StatFormat.Spoken(p.Ast, "assists")}", gameId, p.Score ?? double.NaN)).ToList());

    /// <summary>The tabs and the chosen one's content. An unplayed game has no tabs, only the overview's note.</summary>
    private void RenderTabs()
    {
        var played = ViewModel.Teams.Count > 0;
        // The tabs of a game that is on stand there while its first box score is on the way instead of jumping in with it.
        var coming = !played && ViewModel.FlowLoading;
        Tabs.Visibility = Visible(played || coming);
        var box = played && Tabs.SelectedItem == BoxTab;
        ShotsTab.Visibility = Visible(coming || ViewModel.LiveShots != null || ViewModel.Game is { } game && GameStatusText.Played(game) && ShotChartService.Has(game.Season));
        var shots = played && Tabs.SelectedItem == ShotsTab;
        var preview = !played && !coming && ViewModel.Preview is not null;
        if (preview && Matchup.Visibility == Visibility.Collapsed && IsLoaded) Motion.Fade(Matchup, 200);
        Matchup.Visibility = Visible(preview);
        OverviewPanel.Visibility = Visible(!box && !shots && !preview);
        BoxPanel.Visibility = Visible(box);
        ShotsPanel.Visibility = Visible(shots);
        if (shots) _ = LoadShots();
        else if (played) (_shotPlay, _shot) = (null, null); // else the tab a shot opened is still to come
        _slim.Update();
    }

    private void RenderFlow()
    {
        var game = ViewModel.Game;
        if (game != null)
        {
            // Teams and season first, so the chart draws the flow in the right colours.
            FlowChart.HomeTeamId = game.HomeTeamId;
            FlowChart.AwayTeamId = game.AwayTeamId;
            FlowChart.Season = game.Season;
            FlowChart.HomeAbbr = game.HomeAbbr;
            FlowChart.AwayAbbr = game.AwayAbbr;
        }
        var chances = ViewModel.Flow != null ? ViewModel.Chances : null;
        if (chances != null && FlowKind.Visibility == Visibility.Collapsed && IsLoaded) Motion.Fade(FlowKind, 200);
        FlowKind.Visibility = Visible(chances != null);
        var showsChance = chances != null && FlowKind.SelectedItem == ChanceKind;
        FlowChart.Chances = chances;
        FlowChart.ShowsChances = showsChance;
        FlowChart.Summary = ViewModel.Summary;
        FlowChart.Flow = ViewModel.Flow;
        FlowChart.Visibility = Visible(ViewModel.Flow != null);
        FlowLoadingText.Text = ViewModel.Live != null ? "Loading the game so far…" : "Loading game flow…";
        FlowLoadingPanel.Visibility = Visible(ViewModel.FlowLoading);
        FlowArea.Visibility = Visible(ViewModel.Flow != null || ViewModel.FlowLoading); // no empty gap under the message

        FlowBar.Message = ViewModel.FlowMessage ?? "";
        FlowBar.IsOpen = !string.IsNullOrEmpty(ViewModel.FlowMessage);

        var summary = ViewModel.Summary;
        if (game != null && summary != null && ViewModel.Flow != null)
        {
            SummaryText.Text = $"Largest lead {game.AwayAbbr} {summary.LargestAwayLead} · {game.HomeAbbr} {summary.LargestHomeLead} · " +
                $"{Count(summary.LeadChanges, "lead change", "lead changes")} · {Count(summary.TimesTied, "time tied", "times tied")}";
            SummaryText.Visibility = Visibility.Visible;
        }
        else
        {
            SummaryText.Visibility = Visibility.Collapsed;
        }

        RunsText.Text = string.Join("   ·   ", ViewModel.RunLabels);
        RunsText.Visibility = Visible(ViewModel.RunLabels.Count > 0 && !showsChance);
        if (showsChance && game != null) SummaryText.Text = ChanceText(game, chances!);

        var excitement = ViewModel.Excitement;
        ExcitementPanel.Visibility = Visible(excitement != null);
        if (excitement is { } score) ExcitementText.Text = $"Excitement {score} of 100: more in doubt, and later, than about {score}% of games";
    }

    /// <summary>The winner's worst moment, or who is ahead right now in a game that is on.</summary>
    private string ChanceText(GameSummary game, WinChances chances)
    {
        if (!GameStatusText.Played(game))
        {
            var now = chances.Points[^1].Home;
            return $"The {(now >= 0.5 ? game.HomeName : game.AwayName)} have a {WinChances.Text(Math.Max(now, 1 - now))} chance of winning right now";
        }
        var home = game.HomePts > game.AwayPts;
        var low = chances.Lowest(home);
        var chance = home ? low.Home : 1 - low.Home;
        var name = home ? game.HomeName : game.AwayName;
        return $"The {name} were at their lowest at {Rotations.At(low.Elapsed, end: true)}, with a {WinChances.Text(chance)} chance of winning";
    }

    private void FlowKind_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (IsLoaded) RenderFlow(); // before that the page renders everything anyway
    }

    private void RenderRotations()
    {
        var game = ViewModel.Game;
        var known = ViewModel.Stints is { Count: > 0 };
        // Nothing to show for a game NBA.com has no substitutions of; one it couldn't be asked about says so.
        var failed = !ViewModel.StintsLoading && ViewModel.Stints is null;
        var shown = game != null && GameStatusText.Played(game) && ViewModel.Teams.Count > 0 && Seasons.HasPlayByPlay(game.Season) && (known || ViewModel.StintsLoading || failed);
        RotationCard.Visibility = Visible(shown);
        if (!shown) return;
        RotationRing.IsActive = ViewModel.StintsLoading;
        RotationNote.Text = failed ? "Couldn't get them from NBA.com. Open the game again to retry." : "When each player was on the court. Point at a bar for how that stretch went.";
        RotationChart.Visibility = Visible(!failed);
        var stints = ViewModel.Stints ?? [];
        RotationChart.Show(ViewModel.Teams.Select(t => (t.Name, t.IsHome, Rotations.Rows(t, stints))).ToList(), game!.HomeTeamId, game.AwayTeamId, game.Season,
            known ? Rotations.Periods(stints) : ViewModel.Flow?.Periods ?? 4);
    }

    private void RotationChart_Open(object? sender, int playerId) => _navigator.Go("Player", playerId);

    private static string Count(int n, string one, string many) =>
        $"{n.ToString(CultureInfo.InvariantCulture)} {(n == 1 ? one : many)}";

    private void RenderBox()
    {
        var game = ViewModel.Game;
        var theme = ActualTheme;
        var more = MoreButton.IsChecked == true;
        var saves = SaveId(game).Length > 0;
        BoxColumns.Breakpoint = BoxScoreFit.Breakpoint(more, fouls: !saves, saves);
        _boxFit = FitBox();
        var names = _boxFit.ShortNames ? ShortNames.Of(ViewModel.Teams.SelectMany(t => t.Starters.Concat(t.Bench)).Select(r => r.Name)) : null;
        var teams = ViewModel.Teams.Select(t => TeamItem(t, game, theme, more, Sorted, _boxFit, names)).ToList();
        BoxHint.Text = ViewModel.Teams.Any(t => t.StartersKnown) ? "G, F and C mark the starters. Click a heading to sort." : "Click a heading to sort.";
        if (teams.Count > 0 && !saves) BoxHint.Text += " Performance scores are for the game so far and settle once it is over.";
        if (ViewModel.Teams.Any(t => t.Starters.Concat(t.Bench).Any(r => r.OnCourt))) BoxHint.Text = "A green dot marks who is on the court. " + BoxHint.Text;
        foreach (var (place, i) in new[] { (AwayBox, 0), (HomeBox, 1) })
        {
            place.Content = i < teams.Count ? teams[i] : null;
            place.Visibility = Visible(i < teams.Count);
        }
        foreach (var heading in _headings) FillHeading(heading);
    }

    private static BoxTeamItem TeamItem(BoxTeam team, GameSummary? game, ElementTheme theme, bool more, PlayerSort sort, BoxScoreFit fit,
        IReadOnlyDictionary<string, string>? names)
    {
        var season = game?.Season ?? "";
        // The game's colours, so the two teams stay distinct; a team that isn't in the game keeps its own.
        Rgb accent;
        if (game != null && (team.TeamId == game.HomeTeamId || team.TeamId == game.AwayTeamId))
        {
            var (home, away) = TeamBrushes.ColorsForGame(game.HomeTeamId, game.AwayTeamId, season, theme);
            accent = team.TeamId == game.HomeTeamId ? home : away;
        }
        else
        {
            accent = TeamColors.Visible(team.TeamId, season, theme == ElementTheme.Dark ? TeamSurface.DarkBase : TeamSurface.LightBase);
        }
        var accentBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, accent.R, accent.G, accent.B));
        var fill = TeamBand.Fill(accent, theme == ElementTheme.Dark);
        var bandBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, fill.R, fill.G, fill.B));

        var gameId = SaveId(game);
        var saves = gameId.Length > 0;
        var look = new BoxLook(fit, saves);
        var starters = team.StartersKnown ? team.Starters.Select(p => p.PlayerId).ToHashSet() : [];
        var lines = sort.Order(team.Starters.Concat(team.Bench))
            .Select(r => Line(r, totals: false, accentBrush, Visible(more), gameId, look, names?.GetValueOrDefault(r.Name) ?? r.Name, starters.Contains(r.PlayerId))).ToList();
        lines.Add(Line(team.Totals, totals: true, accentBrush, Visible(more), gameId, look, team.Totals.Name));
        var title = string.IsNullOrEmpty(team.Name) ? team.Abbr : team.Name;
        return new BoxTeamItem(team.TeamId, season, team.Abbr, title, $"{title}, team page", accentBrush, bandBrush, lines, Visible(more),
            fit.MinWidth(more, fouls: !saves, saves), Visible(more || !saves), look);
    }

    private static BoxLineItem Line(BoxRow r, bool totals, Brush accent, Visibility more, string gameId, BoxLook look, string shownName, bool starter = false)
    {
        static string N(int? v) => StatFormat.Count(v);
        var ts = r.Ts is { } share ? (100 * share).ToString("0.0", CultureInfo.InvariantCulture) : "\u2014";
        var automation = $"{r.Name}{(starter ? $", started at {Place(r.Position)}" : "")}{(r.OnCourt ? ", on the court now" : "")}: {(totals ? "" : PerformanceScore.Spoken(r.Score) + ", ")}{(r.Min is StatFormat.Missing or "" ? "" : $"{r.Min} minutes, ")}{r.Pts} points" +
            StatFormat.Spoken(r.Reb, "rebounds") + StatFormat.Spoken(r.Ast, "assists") + StatFormat.Spoken(r.Stl, "steals") + StatFormat.Spoken(r.Blk, "blocks") +
            StatFormat.Spoken(r.Tov, "turnovers") + StatFormat.Spoken(r.Pf, "fouls") +
            $", field goals {r.Fg}, threes {r.Fg3}, free throws {r.Ft}, {(r.Ts is null ? "" : $"true shooting {ts} percent, ")}plus-minus {r.PlusMinus}";
        // The totals row (PlayerId 0) and a player Pivot doesn't know (below 0) are plain text; every other player links.
        var link = !totals && r.PlayerId > 0;
        return new BoxLineItem(r.PlayerId, r.Name, starter ? "\u2002" + (r.Position.Length > 0 ? r.Position : "Starter") : "", r.Min, N(r.Pts), N(r.Reb), N(r.Ast), N(r.Stl), N(r.Blk), N(r.Tov), N(r.Pf),
            r.Fg, r.Fg3, r.Ft, ts, r.PlusMinus,
            Visible(link), Visible(!link), totals ? FontWeights.SemiBold : FontWeights.Normal,
            totals ? new Thickness(0, 1, 0, 0) : new Thickness(0), accent,
            $"Open {r.Name}", $"Add {r.Name} to Compare", automation,
            (starter ? $"{r.Name}, started at {Place(r.Position)}" : r.Name) + (r.OnCourt ? " (on the court now)" : ""), more, gameId, r.Score ?? double.NaN, look, shownName, r.OnCourt);
    }

    private static string Place(string position) => position.Length == 0 ? "tip-off" : char.ToUpperInvariant(position[0]) switch
    {
        'G' => "guard", 'F' => "forward", 'C' => "center", _ => position,
    };

    // ---- Sorting ----

    // The headings of both teams' tables. A new table reuses them without loading them again, so RenderBox refills them.
    private readonly HashSet<Button> _headings = new();

    private void SortHeader_Loading(FrameworkElement sender, object args)
    {
        if (sender is Button button && _headings.Add(button)) FillHeading(button);
    }

    /// <summary>A game that is on is sorted by points until a heading is picked.</summary>
    private PlayerSort Sorted => _sort == PlayerSort.Default && SaveId(ViewModel.Game).Length == 0 ? _sort.By("PTS") : _sort;

    private void FillHeading(Button heading)
    {
        if (heading.Tag is string key) SortHeading.Fill(heading, Sorted, key, key == "PM" ? "+/\u2212" : key);
    }

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        _sort = Sorted.By(key);
        RenderBox();
    }

    // ---- Tabs and sizes ----

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        RenderTabs();
        if (!IsLoaded) return;
        _slim.ToContent();
        Motion.Enter(new FrameworkElement[] { BoxPanel, ShotsPanel, OverviewPanel }.First(p => p.Visibility == Visibility.Visible));
    }

    // ---- Plays ----

    private PlayFilter _playFilter = new();
    private bool _fillingPlays;
    private System.Collections.ObjectModel.ObservableCollection<PlayItem> _playItems = [];

    private sealed record Picked(int Id, string Name)
    {
        public override string ToString() => Name;
    }

    private void RenderPlays()
    {
        var plays = ViewModel.Plays;
        var show = plays.Count > 0 || ViewModel.PlaysLoading || ViewModel.PlaysMessage is not null;
        PlaysCard.Visibility = Visible(show);
        // Beside the plays there is no room for the leaders next to the chart: they go above it.
        FlowColumns.Breakpoint = show ? double.PositiveInfinity : 960;
        PlaysBusy.IsActive = ViewModel.PlaysLoading && plays.Count == 0;
        PlaysKind.Visibility = PlaysPickers.Visibility = PlaysList.Visibility = Visible(plays.Count > 0);
        if (ViewModel.Game is not { } game || plays.Count == 0)
        {
            PlaysNote.Text = ViewModel.PlaysMessage ?? "";
            PlaysNote.Visibility = Visible(PlaysNote.Text.Length > 0);
            return;
        }

        var seen = plays.SelectMany(p => p.Players).ToHashSet();
        var players = ViewModel.Teams.SelectMany(t => t.Starters.Concat(t.Bench).Where(r => seen.Contains(r.PlayerId)).OrderByDescending(r => r.Pts)
            .Select(r => new Picked(r.PlayerId, $"{r.Name} ({t.Abbr})"))).Prepend(new Picked(0, "Every player")).ToList();
        var periods = Enumerable.Range(1, Math.Max(4, plays.Max(p => p.Period))).Select(p => new Picked(p, Clock.PeriodLabel(p))).Prepend(new Picked(0, "Full game")).ToList();
        _fillingPlays = true;
        Fill(PlaysPlayer, players, _playFilter.PlayerId);
        Fill(PlaysPeriod, periods, _playFilter.Period);
        _fillingPlays = false;
        ShowPlays(game);

        // While a game is on this happens every few seconds: a list stays as it is while open, or while nobody new is in it.
        static void Fill(ComboBox box, List<Picked> items, int picked)
        {
            if (box.IsDropDownOpen) return;
            if (box.ItemsSource is not List<Picked> before || !before.ToHashSet().SetEquals(items)) box.ItemsSource = items;
            else items = before;
            box.SelectedItem = items.FirstOrDefault(i => i.Id == picked) ?? items[0];
        }
    }

    /// <summary>The plays that pass the filters, the latest first.</summary>
    private void ShowPlays(GameSummary game)
    {
        var items = _playFilter.Apply(ViewModel.Plays).Select(p => new PlayItem(p, p.TeamId, game.Season,
            p.TeamId == game.HomeTeamId ? game.HomeAbbr : p.TeamId == game.AwayTeamId ? game.AwayAbbr : "", p.Scored ? $"{p.Away}\u2013{p.Home}" : "")).Reverse().ToList();
        PlaysNote.Text = items.Count == 0 ? "No plays like that" : "";
        PlaysNote.Visibility = Visible(items.Count == 0);

        // Only what changed is replaced, so that a new play doesn't throw a reader back to the top.
        var (start, end) = (0, 0);
        var least = Math.Min(items.Count, _playItems.Count);
        while (start < least && items[start] == _playItems[start]) start++;
        while (end < least - start && items[^(end + 1)] == _playItems[^(end + 1)]) end++;
        if (PlaysList.ItemsSource is null || start + end == 0)
        {
            PlaysList.ItemsSource = _playItems = new(items);
            return;
        }
        var atTop = PlaysList.ItemsPanelRoot is ItemsStackPanel { FirstVisibleIndex: <= 0 };
        for (var i = _playItems.Count - end - 1; i >= start; i--) _playItems.RemoveAt(i);
        for (var i = start; i < items.Count - end; i++) _playItems.Insert(i, items[i]);
        if (atTop && start == 0) PlaysList.ScrollIntoView(_playItems[0]);
    }

    private void PlaysKind_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) =>
        Filter(_playFilter with { ScoringOnly = sender.SelectedItem == ScoringPlays });

    private void PlaysPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_fillingPlays) Filter(_playFilter with { PlayerId = (PlaysPlayer.SelectedItem as Picked)?.Id ?? 0, Period = (PlaysPeriod.SelectedItem as Picked)?.Id ?? 0 });
    }

    private void Filter(PlayFilter filter)
    {
        if (filter == _playFilter) return;
        _playFilter = filter;
        if (ViewModel.Game is not { } game || ViewModel.Plays.Count == 0) return;
        PlaysList.ItemsSource = null; // another list, from its top
        ShowPlays(game);
    }

    // ---- Shots ----

    private readonly GameShots _gameShots;
    private bool _fillingShooters;
    private GamePlay? _shotPlay; // the play whose shot is pointed out, until another tab or other shots are picked
    private Shot? _shot; // the same for a shot that was clicked on a chart of a season
    private bool _aiming; // the tab hasn't been set to it yet

    private void ShowShot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: GamePlay play }) return;
        (_shotPlay, _shot, _aiming) = (play, null, true);
        ShotsNote.Text = _gameShots.Note;
        Tabs.SelectedItem = ShotsTab; // gets the shots if they aren't here yet
        ShowShots();
    }

    /// <summary>Picks the shooter of the play that was clicked, and brings their court into view.</summary>
    private void Aim(ShotChart chart, GameSummary game)
    {
        if (!_aiming || _shotPlay is null && _shot is null) return;
        _aiming = false;
        if (Marked(chart) is not { } shot)
        {
            (_shotPlay, _shot) = (null, null);
            ShotsNote.Text = _gameShots.IsLive ? "That shot isn't on the chart yet." : "NBA.com doesn't say where that shot was taken.";
            ShotsNote.Visibility = Visibility.Visible;
            return;
        }
        ShotsNote.Visibility = Visible(ShotsNote.Text.Length > 0);
        var home = shot.TeamId == game.HomeTeamId;
        var box = home ? HomeShooter : AwayShooter;
        _fillingShooters = true;
        box.SelectedItem = (box.ItemsSource as List<Shooter>)?.FirstOrDefault(s => s.Id == shot.PlayerId) ?? box.SelectedItem;
        if (ShotsPeriod.Items.Count > 0) ShotsPeriod.SelectedItem = ShotsPeriod.Items[0];
        _fillingShooters = false;
        // Once the tab has its size.
        if (_restored && _shot is not null) return; // Back goes to where the page was scrolled
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => (home ? HomeShotsCard : AwayShotsCard).StartBringIntoView());
    }

    /// <summary>The shot to point out: the one a play or another chart led to.</summary>
    private Shot? Marked(ShotChart chart) => _shotPlay is { } play ? PlayShots.Find(chart.Shots, ViewModel.Plays, play)
        : _shot is { } shot && chart.Shots.Any(shot.Is) ? chart.Shots.First(shot.Is) : null;

    private async Task LoadShots()
    {
        if (ViewModel.Game is not { } game) return;
        if (ViewModel.LiveShots is null && _gameShots.Chart is null)
        {
            ShotsBusy.IsActive = true;
            ShotsBusy.Visibility = Visibility.Visible;
            ShotsNote.Text = "";
        }
        if (!await _gameShots.UpdateAsync(game.GameId, ViewModel.LiveShots)) return;
        ShotsBusy.IsActive = false;
        ShotsBusy.Visibility = Visibility.Collapsed;
        ShotsNote.Text = _gameShots.Note;
        ShowChart(game);
    }

    private void ShowChart(GameSummary game)
    {
        ShotsNote.Visibility = Visible(ShotsNote.Text.Length > 0);
        ShotsPeriod.Visibility = ShotsColumns.Visibility = Visible(_gameShots.Chart is { Shots.Count: > 0 });
        RenderShots(game);
    }

    private sealed record Shooter(int Id, string Name)
    {
        public override string ToString() => Name;
    }

    private void RenderShots(GameSummary game)
    {
        if (_gameShots.Chart is not { } chart) return;
        _fillingShooters = true;
        foreach (var (team, abbr, name, logo, title, box) in new[]
        {
            (game.AwayTeamId, game.AwayAbbr, game.AwayName, AwayShotsLogo, AwayShotsTitle, AwayShooter), (game.HomeTeamId, game.HomeAbbr, game.HomeName, HomeShotsLogo, HomeShotsTitle, HomeShooter),
        })
        {
            (logo.TeamId, logo.Season, logo.Abbreviation) = (team, game.Season, abbr);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(title, name);
            var picked = (box.SelectedItem as Shooter)?.Id ?? 0;
            var shooters = chart.Shots.Where(s => s.TeamId == team).GroupBy(s => s.PlayerId).OrderByDescending(g => g.Count())
                .Select(g => new Shooter(g.Key, NameOf(g.Key))).Prepend(new Shooter(0, "All players")).ToList();
            // In a game that is on this happens every few seconds: the list stays as it is while open, or while nobody new has shot.
            if (box.ItemsSource is List<Shooter> before && (box.IsDropDownOpen || before.ToHashSet().SetEquals(shooters))) continue;
            box.ItemsSource = shooters;
            box.SelectedItem = shooters.FirstOrDefault(s => s.Id == picked) ?? shooters[0];
        }
        NameShotCards();
        // The whole game, then its quarters and overtimes.
        var periods = Math.Max(4, chart.Shots.Select(s => (int)s.Period).DefaultIfEmpty(0).Max());
        if (ShotsPeriod.Items.Count != periods + 1)
        {
            ShotsPeriod.Items.Clear();
            for (var p = 0; p <= periods; p++) ShotsPeriod.Items.Add(new SelectorBarItem { Text = p == 0 ? "Full game" : Clock.PeriodLabel(p), Tag = p });
            ShotsPeriod.SelectedItem = ShotsPeriod.Items[0];
        }
        _fillingShooters = false;
        ShowShots();
    }

    private void ShotsCard_SizeChanged(object sender, SizeChangedEventArgs e) => NameShotCards();

    /// <summary>A narrow card has room for the team's abbreviation beside the list of players, but not for its name.</summary>
    private void NameShotCards()
    {
        if (ViewModel.Game is not { } game) return;
        AwayShotsTitle.Text = AwayShotsCard.ActualWidth is > 0 and < 430 ? game.AwayAbbr : game.AwayName;
        HomeShotsTitle.Text = HomeShotsCard.ActualWidth is > 0 and < 430 ? game.HomeAbbr : game.HomeName;
    }

    private string NameOf(int player) => ViewModel.Teams.SelectMany(t => t.Starters.Concat(t.Bench)).FirstOrDefault(r => r.PlayerId == player)?.Name ?? "A player";

    private void ShowShots()
    {
        if (_gameShots.Chart is not { } chart || ViewModel.Game is not { } game) return;
        Aim(chart, game);
        var marked = Marked(chart);
        var period = ShotsPeriod.SelectedItem?.Tag as int? ?? 0;
        var when = period == 0 ? "" : $", {Clock.PeriodLabel(period)}";
        foreach (var (team, name, box, court) in new[] { (game.AwayTeamId, game.AwayName, AwayShooter, AwayShots), (game.HomeTeamId, game.HomeName, HomeShooter, HomeShots) })
        {
            var who = box.SelectedItem as Shooter;
            var shots = chart.Shots.Where(s => s.TeamId == team && (who is null or { Id: 0 } || s.PlayerId == who.Id) && (period == 0 || s.Period == period)).ToList();
            court.Show(chart with { Shots = shots }, every: true, (who is { Id: > 0 } ? who.Name : name) + when, who is null or { Id: 0 } ? NameOf : null, marked is { } one && shots.Contains(one) ? one : null);
        }
    }

    /// <summary>The team's or player's shots as they are on the page: of the whole game or of the quarter picked.</summary>
    private (Func<FrameworkElement>, string)? ShotsPicture(bool home)
    {
        if (_gameShots.Chart is not { } chart || ViewModel.Game is not { } game) return null;
        var (team, abbr, name, box) = home ? (game.HomeTeamId, game.HomeAbbr, game.HomeName, HomeShooter) : (game.AwayTeamId, game.AwayAbbr, game.AwayName, AwayShooter);
        var player = box.SelectedItem is Shooter { Id: > 0 } one ? one : null;
        var period = ShotsPeriod.SelectedItem?.Tag as int? ?? 0;
        var shots = chart.Shots.Where(s => s.TeamId == team && (player is null || s.PlayerId == player.Id) && (period == 0 || s.Period == period)).ToList();
        var who = new ShareSubject(player?.Id ?? 0, player?.Name ?? name, team, game.Season, abbr);
        var day = game.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
        var about = $"{(home ? "vs" : "at")} {(home ? game.AwayName : game.HomeName)} \u00b7 {day}{(period == 0 ? "" : $" \u00b7 {Clock.PeriodLabel(period)}")}";
        return (() => SharePicture.Shots(who, about, chart with { Shots = shots }, every: true), $"{who.Name} shots {day}");
    }

    private void ShareLine_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem item) return;
        if (item.Tag is BoxLineItem { PlayerId: > 0 } line) ShareButton.ShareLine(this, line.GameId, line.PlayerId);
        else if (item.Tag is LeaderItem { PlayerId: > 0 } leader) ShareButton.ShareLine(this, leader.GameId, leader.PlayerId);
    }

    private void Shooter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_fillingShooters) PickShots();
    }

    private void ShotsPeriod_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_fillingShooters) PickShots();
    }

    private void PickShots()
    {
        (_shotPlay, _shot) = (null, null);
        ShowShots();
    }

    private void MoreButton_Click(object sender, RoutedEventArgs e) => RenderBox();

    private BoxScoreFit _boxFit;

    /// <summary>Roomy until the page has a width; <see cref="BoxColumns_SizeChanged"/> then sees to it before anything is drawn.</summary>
    private BoxScoreFit FitBox()
    {
        var saves = SaveId(ViewModel.Game).Length > 0;
        return BoxColumns.ActualWidth <= 0 ? default : BoxScoreFit.For(BoxColumns.ActualWidth, MoreButton.IsChecked == true, fouls: !saves, saves, Sorted.Key);
    }

    private void BoxColumns_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width != e.PreviousSize.Width && FitBox() != _boxFit) RenderBox();
    }

    /// <summary>The columns fill the card, and scroll sideways only below their minimum width.</summary>
    private void BoxScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is ScrollViewer { Content: FrameworkElement content })
            content.Width = Math.Max(0, e.NewSize.Width - content.Margin.Left - content.Margin.Right); // its MinWidth wins in a narrower card
    }

    private void ContentScroll_SizeChanged(object sender, SizeChangedEventArgs e) => FitChart();

    private void LeadersCard_SizeChanged(object sender, SizeChangedEventArgs e) => FitChart();

    private void FitChart()
    {
        var rest = OverviewWithoutChart + (LabelTextBlock.Visibility == Visibility.Visible ? LabelHeight : 0)
            + (ArenaPanel.Visibility == Visibility.Visible ? ArenaHeight : 0);
        // Above the chart, not beside it, the leaders take from its height.
        if (LeadersCard.Visibility == Visibility.Visible && LeadersCard.ActualWidth > FlowColumns.ActualWidth - 1) rest += LeadersCard.ActualHeight + FlowColumns.RowSpacing;
        if (ContentScroll.ActualHeight > 0) FlowArea.Height = Math.Clamp(ContentScroll.ActualHeight - rest, 280, 560);
    }

    // ---- UI → navigation and Compare ----

    private void PlayerLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int id } && id > 0) _navigator.Go("Player", id);
    }

    private void AwayNameLink_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Game is { } g) GoToTeam(g.AwayTeamId, g.Season);
    }

    private void HomeNameLink_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Game is { } g) GoToTeam(g.HomeTeamId, g.Season);
    }

    /// <summary>A box score heading: the team's page for the game's season.</summary>
    private void TeamLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int id } && ViewModel.Game is { } g) GoToTeam(id, g.Season);
    }

    private void GoToTeam(int teamId, string season)
    {
        if (teamId != 0) _navigator.Go("Team", new TeamRef(teamId, season.Length > 0 ? season : null));
    }

    private void PopOut_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: BoxLineItem { PlayerId: > 0 } item } || ViewModel.Game is not { } game) return;
        if (XamlRoot is not { ContentIslandEnvironment.AppWindowId: var id }) return;
        try { _minis.Open(game.GameId, item.PlayerId, item.Name, Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id)); }
        catch (Exception ex) { ShowError("Couldn't open the mini window", ex); }
    }

    private void AddToCompare_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: BoxLineItem item } || item.PlayerId == 0) return;
        string note;
        try
        {
            note = CompareNote.Add(_compare, item.PlayerId, item.Name);
        }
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
