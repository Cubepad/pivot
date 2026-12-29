using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.Core.Data;
using Pivot.Core.Live;
using Pivot.Core.Players;
using Pivot.Core.Scores;
using Pivot.Core.Stats;
using Pivot.Core.StatSearch;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>
/// A career table row, formatted for display: a season, one team's share of a season with a trade (the season is then left
/// blank and the row is quieter), or the whole career.
/// </summary>
public sealed record CareerItem(CareerSeasonRow Row, bool IsPart, string Games, string Pts, string Reb, string Ast,
    string FgPct, string Fg3Pct, string FtPct, string TsPct, string RtsPct, string AutomationName, double Score)
{
    public string Season => IsPart ? "" : Row.Season;
    public double Opacity => IsPart ? 0.75 : 1;
    public Windows.UI.Text.FontWeight Weight => Row.Season == PlayerViewModel.WholeCareer ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;

    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

/// <summary>A row of the splits table. The first of each group stands a little apart from the one above.</summary>
public sealed record SplitItem(string Label, string Games, double Score, string Pts, string Reb, string Ast, string Ts, Thickness Space)
{
    public string Spoken => $"{Label}: {Games} games, {PerformanceScore.SpokenAverage(Score)}, {Pts} points, {Reb} rebounds, {Ast} assists, TS {Ts}";
}

/// <summary>A career high and the game it came in.</summary>
public sealed record HighItem(CareerHigh High)
{
    private bool IsScore => High.Stat == "SCORE";
    public string Number => IsScore ? "" : High.Value.ToString("0", CultureInfo.CurrentCulture);
    public double Score => IsScore ? High.Value : double.NaN;
    public Visibility BadgeVisibility => IsScore ? Visibility.Visible : Visibility.Collapsed;
    public string Where => $"{High.Matchup} · {High.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}" + (High.Times > 1 ? $" · {High.Times} times" : "");
    public override string ToString() => $"{High.Label}: {(IsScore ? PerformanceScore.Text(High.Value) : Number)}, {Where}";
}

/// <summary>One tile of the season: a stat's name and its formatted per-game value.</summary>
public sealed record SeasonTile(string Label, string Value, string Place = "", string Tip = "")
{
    /// <summary>A place in the first ten stands out.</summary>
    public Visibility TopVisibility { get; init; } = Visibility.Collapsed;
    public Visibility PlaceVisibility => TopVisibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>The ranking a click opens; null for a stat without one.</summary>
    public RankingLink? Link { get; init; }
    public bool CanOpen => Link is not null;
    public string AutomationName => (Tip.Length > 0 ? $"{Label}: {Value}, {Tip}" : $"{Label}: {Value}") + (CanOpen ? ". Opens the league's ranking" : "");
}

/// <summary>A game log row, formatted for display. Clicking it opens <see cref="GameId"/>.</summary>
public sealed record GameLogItem(string Date, string Matchup, string Result, string Min, string Pts, string Reb, string Ast,
    string PlusMinus, string AutomationName, string GameId, double Score)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

public sealed partial class PlayerPage : Page, IPageState
{
    private readonly CompareViewModel _compare;
    private readonly Navigator _navigator;
    private static readonly (string Label, string Unit, Func<GameLogRow, double?> Value)[] ChartStats =
    [
        ("Performance score", "performance score", g => g.Score), ("Points", "points", g => g.Pts), ("Rebounds", "rebounds", g => g.Reb),
        ("Assists", "assists", g => g.Ast), ("Minutes", "minutes", g => g.Min),
    ];

    private bool _syncingSeasons;
    private int _chart; // the stat picked for the chart; a season without it shows points
    private bool _showingChart;
    private readonly ScrollRestore _scroll;
    private readonly Controls.SlimHeader _slim;
    private readonly LiveScores _live;
    private readonly ShellViewModel _shell;
    private readonly Core.Injuries.InjuryService _injuries;
    private bool _ready; // the player has been read and drawn
    private State? _restore; // what Back or Forward asked for while the player was still being read

    public PlayerViewModel ViewModel { get; }

    public PlayerPage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so the subscription below dies with it.
        ViewModel = services.GetRequiredService<PlayerViewModel>();
        _compare = services.GetRequiredService<CompareViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        _live = services.GetRequiredService<LiveScores>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _injuries = services.GetRequiredService<Core.Injuries.InjuryService>();
        InitializeComponent();
        _scroll = new ScrollRestore(() => PageScroll);
        _slim = new Controls.SlimHeader(PageScroll, ContentColumn, HeaderCard, Tabs, SlimBar, SlimTabs); // before a tab is picked, which uses it
        Tabs.SelectedItem = OverviewTab; // not IsSelected in the XAML: the bar re-applies that on load, over a restored tab
        CareerBar.SelectedItem = CareerRegular;
        foreach (var s in ChartStats) ChartBox.Items.Add(s.Label);
        ChartBox.SelectedIndex = 0;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        // The live scores and the shell outlive this page: listen to them only while loaded.
        Unloaded += (_, _) =>
        {
            _live.Changed -= OnLiveChanged;
            _shell.SyncCompleted -= OnSyncCompleted;
            _injuries.Changed -= OnInjuriesChanged;
        };
        Loaded += (_, _) =>
        {
            _live.Changed -= OnLiveChanged; // Loaded can repeat without an Unloaded in between
            _live.Changed += OnLiveChanged;
            _shell.SyncCompleted -= OnSyncCompleted;
            _shell.SyncCompleted += OnSyncCompleted;
            _injuries.Changed -= OnInjuriesChanged;
            _injuries.Changed += OnInjuriesChanged;
            _ = _injuries.RefreshAsync(); // never faults
            ViewModel.ShowLive();
            if (_ready) _scroll.TryApply(); // else when the player is there
        };
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        try
        {
            var at = e.Parameter as PlayerSeason;
            if (!await ViewModel.LoadAsync(at?.PlayerId ?? (e.Parameter is int id ? id : 0))) return; // the page was left meanwhile
            if (at is not null && ViewModel.SeasonOptions.Contains(at.Season)) ViewModel.Season = at.Season;
        }
        catch (Exception ex)
        {
            ShowError("Couldn't load the player", ex);
        }
        Shots.SetPlayer(ViewModel.PlayerId, ViewModel.Name, ViewModel.Played);
        RenderAll();
        _ready = true;
        if (_restore is { } state)
        {
            _restore = null;
            RestoreState(state);
        }
        PagePanel.Opacity = 1;
        PagePanel.IsHitTestVisible = true;
        if (IsLoaded) _scroll.TryApply();
    }

    private void OnLiveChanged(object? sender, EventArgs e) => ViewModel.ShowLive();

    private void OnInjuriesChanged(object? sender, EventArgs e)
    {
        if (!_ready) return; // the player is still being read, the new list with them
        try { ViewModel.RefreshInjury(); }
        catch (Exception ex) { App.Log(ex, "Reading the player's injury failed"); }
    }

    /// <summary>The game being played may have its result now, and the next one its time.</summary>
    private void OnSyncCompleted(object? sender, EventArgs e)
    {
        try { ViewModel.RefreshNext(); }
        catch (Exception ex) { App.Log(ex, "Reading the player's next game failed"); }
    }

    /// <summary>At the top of the page, so the page goes there.</summary>
    private void ShowError(string title, Exception ex)
    {
        (ErrorBar.Title, ErrorBar.Message, ErrorBar.IsOpen) = (title, ex.Message, true);
        _scroll.Cancel();
        PageScroll.ChangeView(null, 0, null);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.CancelLoad();
    }

    /// <summary>The tab and what was picked on each; the player is the parameter.</summary>
    private sealed record State(string? Tab, string LogSeason, string Season, int Chart, bool CareerPlayoffs, double Scroll, Controls.ShotsView.Picks Shots);

    public object? SaveState() => !_ready ? _restore : new State(Tabs.SelectedItem?.Name, ViewModel.LogSeason, ViewModel.Season, _chart, ViewModel.CareerPlayoffs, _scroll.Offset, Shots.Picked);

    /// <summary>Called after OnNavigatedTo, whose load is most likely still running: it waits for the season lists.</summary>
    public void RestoreState(object state)
    {
        if (state is not State s) return;
        if (!_ready)
        {
            _restore = s;
            return;
        }
        Shots.Picked = s.Shots; // before its tab shows and loads it
        if (Tabs.Items.FirstOrDefault(i => i.Name == s.Tab) is { } tab) Tabs.SelectedItem = tab;
        ShowTab(); // the bar raises its change later when it isn't loaded yet, which must not cancel the scroll below
        if (ViewModel.SeasonOptions.Contains(s.Season)) ViewModel.Season = s.Season;
        if (s.Chart >= 0) ChartBox.SelectedIndex = s.Chart;
        CareerBar.SelectedItem = s.CareerPlayoffs ? CareerPlayoffs : CareerRegular;
        ViewModel.CareerPlayoffs = s.CareerPlayoffs; // the bar raises its change later
        RenderSeasonPicker();
        _scroll.Request(s.Scroll); // applied on Loaded, after the game log below has been rebuilt
        if (s.LogSeason == ViewModel.LogSeason || !ViewModel.LogSeasons.Contains(s.LogSeason)) return;
        try { ViewModel.LogSeason = s.LogSeason; } // rebuilds the game log, which renders through PropertyChanged
        catch (Exception ex)
        {
            ShowError("Couldn't show the game log", ex);
        }
        RenderSeasonPicker();
    }

    // ---- x:Bind helpers ----

    public Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public string CompareLabel(string name) => $"Compare {name}";

    // ---- View model → UI ----

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.Bio):
            case nameof(PlayerViewModel.AgeText):
            case nameof(PlayerViewModel.Team):
                RenderHeader();
                break;
            case nameof(PlayerViewModel.Next):
                RenderNext();
                break;
            case nameof(PlayerViewModel.Injury):
                Injury.Show(ViewModel.Injury);
                break;
            case nameof(PlayerViewModel.IsFavourite):
                RenderStar();
                break;
            case nameof(PlayerViewModel.Honours):
            case nameof(PlayerViewModel.HonoursFailed):
                RenderHonours();
                break;
            case nameof(PlayerViewModel.GameLog):
                RenderGameLog();
                break;
            case nameof(PlayerViewModel.RecentGames):
                RenderRecent();
                break;
            case nameof(PlayerViewModel.SeasonRts): // the league averages arrived after the page was shown
                RenderSeason();
                break;
            case nameof(PlayerViewModel.Ranks): // read after the page is shown
                RenderSeason();
                break;
            case nameof(PlayerViewModel.Figures):
            case nameof(PlayerViewModel.FiguresLoading):
                RenderSeason();
                RenderClutch();
                break;
            case nameof(PlayerViewModel.Similar):
                RenderSimilar();
                break;
            case nameof(PlayerViewModel.SeasonGames): // the last a change of season sets
                _ = ViewModel.LoadRanksAsync();
                _ = ViewModel.LoadFiguresAsync();
                _ = ViewModel.LoadSimilarAsync();
                RenderSeason();
                RenderClutch();
                RenderBreakdown();
                break;
            case nameof(PlayerViewModel.Career):
                RenderCareer();
                break;
        }
    }

    private void RenderAll()
    {
        RenderHeader();
        RenderNext();
        Injury.Show(ViewModel.Injury);
        RenderStar();
        RenderHonours();
        RenderSeason();
        RenderClutch();
        RenderBreakdown();
        RenderHighs();
        RenderCareer();
        RenderSeasonPicker();
        RenderGameLog();
        RenderRecent();
    }

    private void RenderHeader()
    {
        var bio = ViewModel.Bio;
        var rows = new List<SeasonTile>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) rows.Add(new SeasonTile(label, value));
        }
        AboutText.Text = string.Join(" · ", new[] { ViewModel.Team, ViewModel.Position.Length > 0 ? ViewModel.Position : bio?.Position }.Where(s => !string.IsNullOrWhiteSpace(s)));
        AboutText.Visibility = Visible(AboutText.Text.Length > 0);
        PhotoTile.SetTeam(ViewModel.LastTeam?.TeamId ?? 0, ViewModel.LastTeam?.Season ?? "");
        Add("Height", HeightText(bio?.Height));
        // "Age 41" or "Born 1978": the first word is the label.
        if (ViewModel.AgeText.Split(' ', 2) is [var label, var value]) Add(label, value);
        Add("Draft", Draft(bio, ViewModel.Drafted));
        SlimBadge.Score = ViewModel.Score?.Average ?? double.NaN;
        ScorePanel.Visibility = Visible(ViewModel.Score != null);
        if (ViewModel.Score is { } score)
        {
            SeasonBadge.Score = score.Average;
            BestBadge.Score = score.Best;
            SeasonScoreText.Text = $"{score.Season} average · {score.Games} {(score.Games == 1 ? "game" : "games")}";
        }
        DetailsRepeater.ItemsSource = rows;
        DetailsCard.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenderNext()
    {
        var next = ViewModel.Next;
        NextPanel.Visibility = Visible(next is not null);
        NextDot.Visibility = Visible(next is { IsOn: true });
        NextText.Text = next?.Text ?? "";
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Next is { } next) _navigator.Go("Game", next.GameId);
    }

    /// <summary>"6-9" → "6′9″"; anything else as given.</summary>
    private static string? HeightText(string? height)
    {
        if (string.IsNullOrWhiteSpace(height)) return null;
        var m = Regex.Match(height, @"^(\d+)-(\d+)$");
        return m.Success ? $"{m.Groups[1].Value}′{m.Groups[2].Value}″" : height;
    }

    private static string? Draft(PlayerBio? bio, Pivot.Core.Awards.DraftPick? pick)
    {
        // The draft list knows the team too, and is stored: no waiting for the bio.
        if (pick is not null)
            return string.Join(", ", new[] { pick.Year.ToString(CultureInfo.InvariantCulture), pick.Round is { } r ? $"round {r}" : "", pick.Overall is { } n ? $"pick {n}" : "" }.Where(s => s.Length > 0))
                + (pick.Team.Length > 0 ? $" ({pick.Team})" : "");
        if (bio?.DraftYear is not { } year) return null;
        if (bio.DraftRound is { } round && bio.DraftNumber is { } number) return $"{year}, round {round}, pick {number}";
        return $"{year}";
    }

    /// <summary>A button for each award; its tooltip has the seasons and a click lists them in advanced search.</summary>
    private void RenderHonours()
    {
        var honours = ViewModel.Honours;
        HonoursText.Text = honours is { Count: > 0 } ? "" : honours is not null ? "None" : ViewModel.HonoursFailed ? "Couldn't get them from NBA.com" : "Getting them from NBA.com…";
        HonoursText.Visibility = Visible(HonoursText.Text.Length > 0);
        HonoursRow.Children.Clear();
        foreach (var h in honours ?? [])
        {
            var button = new Button { Content = h.Text, CornerRadius = new CornerRadius(16), Height = 32, Padding = new Thickness(12, 0, 12, 0) };
            var seasons = string.Join(", ", h.Seasons);
            ToolTipService.SetToolTip(button, seasons);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{h.Text}: {seasons}");
            button.Click += (_, _) => _navigator.Go("StatSearch", h.Question(ViewModel.Name));
            HonoursRow.Children.Add(button);
        }
    }

    private void RenderSeason()
    {
        var season = ViewModel.Season;
        var totals = ViewModel.SeasonTotals;
        SeasonTitle.Text = totals == null
            ? "Regular season"
            : $"{season} regular season · {totals.Games} {(totals.Games == 1 ? "game" : "games")}";
        NoSeasonText.Visibility = Visible(totals == null);
        TilesRepeater.Visibility = Collapsed(totals == null);
        var ranks = ViewModel.Ranks;
        RanksNote.Text = totals == null || ranks.MinGames == 0 ? "" : ranks.Places.Count == 0 ? $"Not ranked: played fewer than {ranks.MinGames} games"
            : $"Places in the NBA, among players with at least {ranks.MinGames} {(ranks.MinGames == 1 ? "game" : "games")}";
        SeasonTile Tile(string label, string key, double? value, string? rankedBy = null)
        {
            var place = ranks.Places.GetValueOrDefault(rankedBy ?? key);
            var tile = new SeasonTile(label, StatFormat.Format(key, value, StatView.PerGame)) { Link = Link(rankedBy ?? key, place) };
            return place is null ? tile : tile with
            {
                Place = place.Text, Tip = $"{place.Text} of {place.Of} players", TopVisibility = Visible(place.Rank <= 10),
            };
        }
        var tiles = new List<SeasonTile>
        {
            Tile("Points", "PTS", totals?.Value("PTS", StatView.PerGame)),
            Tile("Rebounds", "REB", totals?.Value("REB", StatView.PerGame)),
            Tile("Assists", "AST", totals?.Value("AST", StatView.PerGame)),
            Tile("Steals", "STL", totals?.Value("STL", StatView.PerGame)),
            Tile("Blocks", "BLK", totals?.Value("BLK", StatView.PerGame)),
            Tile("3P%", "3P%", totals?.Fg3Pct),
            Tile("TS%", "TS%", totals?.TsPct),
            Tile("rTS%", "rTS%", ViewModel.SeasonRts, "TS%"), // the season's TS% less one number: the same order
        };
        if (ViewModel.HasFigures)
        {
            var own = ViewModel.Figures.Ratings;
            tiles.AddRange([
                Figure("Usage", StatNames.Usage, own?.Usage, "Share of the team's plays they end while on the court"),
                Figure("Off. rating", StatNames.OffRating, own?.Off, "Points the team scores per 100 possessions with them on the court"),
                Figure("Def. rating", StatNames.DefRating, own?.Def, "Points the team allows per 100 possessions with them on the court; lower is better"),
                Figure("Net rating", StatNames.NetRating, own?.Net, "Offensive rating minus defensive rating"),
            ]);
        }
        TilesRepeater.ItemsSource = tiles;
        FitTiles();
    }

    private RankingLink? Link(string stat, LeaguePlace? place, bool clutch = false) =>
        ViewModel.Season is { Length: > 0 } season ? RankingLink.To(stat, season, ViewModel.PlayerId, place?.Rank ?? 0, clutch) : null;

    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Controls.Card { Tag: SeasonTile { Link: { } link } }) _navigator.Go("Players", link);
    }

    /// <summary>A tile of NBA.com's figures: what it means, and its place in the league when there is one.</summary>
    private SeasonTile Figure(string label, string key, double? value, string meaning)
    {
        var place = ViewModel.Figures.Places.GetValueOrDefault(key);
        var tile = new SeasonTile(label, StatFormat.Format(key, value, StatView.PerGame), Tip: meaning) { Link = Link(key, place) };
        return place is null ? tile : tile with
        {
            Place = place.Text, Tip = $"{meaning}\n{place.Text} of {place.Of} {SeasonFigures.Ranked}", TopVisibility = Visible(place.Rank <= 10),
        };
    }

    /// <summary>What the player does in the last five minutes of close games.</summary>
    private void RenderClutch()
    {
        ClutchCard.Visibility = Visible(ViewModel.HasFigures && ViewModel.SeasonTotals != null);
        var line = ViewModel.Figures.Clutch;
        ClutchRepeater.Visibility = Visible(line != null);
        const string what = "The last five minutes and overtime, while the teams are within five points";
        ClutchNote.Text = line is not null ? $"{what} \u00b7 {line.Games} {(line.Games == 1 ? "game" : "games")}, averages per game"
            : ViewModel.FiguresLoading ? "Getting them from NBA.com\u2026" : ViewModel.Figures.Stored ? $"{what} \u00b7 none this season" : "Couldn't get them from NBA.com";
        if (line is null) return;
        SeasonTile Average(string label, string key, double total) => new(label, StatFormat.Format(key, total / line.Games, StatView.PerGame)) { Link = Link(key, null, clutch: true) };
        SeasonTile Rate(string label, string key, double? value, int made, int tried) => new(label, StatFormat.Format(key, value, StatView.PerGame), $"{made} of {tried}", $"{made} of {tried} in all") { Link = Link(key, null, clutch: true) };
        var points = Average("Points", "PTS", line.Pts);
        if (ViewModel.Figures.Places.GetValueOrDefault("PTS") is { } place)
            points = points with { Link = Link("PTS", place, clutch: true), Place = place.Text, Tip = $"{place.Text} of {place.Of} players in at least half as many clutch games as anyone", TopVisibility = Visible(place.Rank <= 10) };
        ClutchRepeater.ItemsSource = new List<SeasonTile>
        {
            points,
            Rate("FG%", "FG%", line.FgPct, line.Fgm, line.Fga),
            Rate("3P%", "3P%", line.Fg3Pct, line.Fg3m, line.Fg3a),
            Rate("FT%", "FT%", line.FtPct, line.Ftm, line.Fta),
            Average("Rebounds", "REB", line.Reb),
            Average("Assists", "AST", line.Ast),
            new SeasonTile("+/\u2212", StatNames.Cell("PLUS_MINUS", line.PlusMinus, StatShow.Totals), "in all", "Points the team won those minutes by with them on the court, over the season") { Link = Link("PLUS_MINUS", null, clutch: true) },
            new SeasonTile("Record", $"{line.Wins}\u2013{line.Games - line.Wins}", "won\u2013lost", "Games with clutch minutes the team won and lost"),
        };
    }

    private static readonly IReadOnlyList<string> SimilarColumns = ["PTS", "REB", "AST", "MIN", "TS%", "FG3M", "STL", "BLK"];
    private double _similarWidth;

    private void RenderSimilar()
    {
        var (own, others) = (ViewModel.Similar.Own, ViewModel.Similar.Others);
        var shown = own is not null && others.Count > 0;
        if (shown && SimilarCard.Visibility == Visibility.Collapsed && IsLoaded) Controls.Motion.Fade(SimilarCard, 200);
        SimilarCard.Visibility = Visible(shown);
        if (shown) ShowSimilar();
    }

    private void SimilarPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _similarWidth) >= 1) ShowSimilar();
    }

    /// <summary>The table with the columns that fit, the player's own season on top.</summary>
    private void ShowSimilar()
    {
        if (ViewModel.Similar is not { Own: { } own, Others: var others } || SimilarPanel.ActualWidth <= 0) return;
        _similarWidth = SimilarPanel.ActualWidth;
        var name = Math.Clamp(_similarWidth * 0.4, 250, 320);
        var known = SimilarColumns.Where(c => Values(own.Averages)[c] is not null).ToList(); // nobody counted steals in 1965
        var columns = StatResultRow.Fit(known, new HashSet<string>(), _similarWidth - 24, name);
        var query = new StatQuery { BySeason = true, Show = StatShow.Averages, Period = StatPeriod.AllTime, Sort = "" };
        StatResultRow.FillNames(SimilarHeader, columns, name);
        SimilarList.ItemsSource = others.Prepend(own).Select((s, i) => new StatResultItem(
            new StatRow(i, s.Averages.PlayerId, s.Name, s.TeamId, s.TeamAbbr, s.Averages.Season, s.Averages.Games, Values(s.Averages)), query, columns, new HashSet<string>(), i == 0, name)).ToList();

        static Dictionary<string, double?> Values(SeasonAverages a) => new()
        {
            ["PTS"] = a.Pts, ["REB"] = a.Reb, ["AST"] = a.Ast, ["MIN"] = a.Min, ["TS%"] = a.Ts, ["FG3M"] = a.Fg3m, ["STL"] = a.Stl, ["BLK"] = a.Blk,
        };
    }

    private void Similar_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StatResultItem { Marked: false, Row: var row }) _navigator.Go("Player", new PlayerSeason(row.PlayerId, row.Season));
    }

    private void RenderBreakdown()
    {
        ChartCard.Visibility = SplitsCard.Visibility = Visible(ViewModel.SeasonTotals != null);
        RenderChart();
        string F(string key, double? v) => StatFormat.Format(key, v, StatView.PerGame);
        var group = "";
        SplitsRepeater.ItemsSource = ViewModel.Splits.Select(s =>
        {
            var apart = group.Length > 0 && s.Group != group;
            group = s.Group;
            return new SplitItem(s.Label, s.Games.ToString(CultureInfo.CurrentCulture), s.Score ?? double.NaN, F("PTS", s.Pts), F("REB", s.Reb), F("AST", s.Ast), F("TS%", s.TsPct),
                new Thickness(0, apart ? 12 : 0, 0, 0));
        }).ToList();
    }

    private void RenderChart()
    {
        var i = ViewModel.SeasonGames.Count > 0 && ViewModel.SeasonGames.All(g => ChartStats[_chart].Value(g) is null) ? 1 : _chart;
        _showingChart = true;
        ChartBox.SelectedIndex = i;
        _showingChart = false;
        Bars.Show(ViewModel.SeasonGames, ChartStats[i].Value, ChartStats[i].Unit, scores: i == 0);
    }

    private void RenderHighs()
    {
        HighsCard.Visibility = Visible(ViewModel.Highs.Count > 0);
        HighsNote.Text = ViewModel.PartialCareer ? $"Playoffs included. {PlayerViewModel.PartialCareerText}." : "Playoffs included";
        HighsList.ItemsSource = ViewModel.Highs.Select(h => new HighItem(h)).ToList();
    }

    private void RenderCareer()
    {
        CareerItem Item(CareerSeasonRow r, bool part)
        {
            string F(string key, double? v) => StatFormat.Format(key, v, StatView.PerGame);
            var item = new CareerItem(r, part, r.Games.ToString(CultureInfo.InvariantCulture),
                F("PTS", r.Pts), F("REB", r.Reb), F("AST", r.Ast), F("FG%", r.FgPct), F("3P%", r.Fg3Pct), F("FT%", r.FtPct), F("TS%", r.TsPct), F("rTS%", r.RtsPct), "", r.Score ?? double.NaN);
            return item with
            {
                AutomationName = $"{r.Season}, {string.Join(" and ", r.Teams.Select(t => t.Abbr))}: {item.Games} games, {PerformanceScore.SpokenAverage(r.Score)}, {item.Pts} points, {item.Reb} rebounds, {item.Ast} assists, " +
                    $"FG {item.FgPct}, 3P {item.Fg3Pct}, FT {item.FtPct}, TS {item.TsPct}, relative TS {item.RtsPct}",
            };
        }
        var items = ViewModel.Career.SelectMany(r => r.ByTeam.Select(t => Item(t, true)).Prepend(Item(r, false))).ToList();
        CareerList.ItemsSource = items;
        CareerScroll.Visibility = Collapsed(items.Count == 0);
        NoCareerText.Visibility = Visible(items.Count == 0 && !ViewModel.NotFound);
    }

    private void RenderSeasonPicker()
    {
        _syncingSeasons = true;
        try
        {
            SeasonBox.ItemsSource = ViewModel.SeasonOptions;
            SeasonBox.SelectedItem = ViewModel.SeasonOptions.Contains(ViewModel.Season) ? ViewModel.Season : null;
            SeasonBox.Visibility = Visible(ViewModel.SeasonOptions.Count > 1);
            LogSeasonBox.ItemsSource = ViewModel.LogSeasons;
            LogSeasonBox.SelectedItem = ViewModel.LogSeasons.Contains(ViewModel.LogSeason) ? ViewModel.LogSeason : null;
            LogSeasonBox.Visibility = Collapsed(ViewModel.LogSeasons.Count == 0);
        }
        finally { _syncingSeasons = false; }
    }

    private static List<GameLogItem> LogItems(IEnumerable<GameLogRow> rows) =>
        rows.Select(g =>
        {
            var date = g.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
            var min = StatFormat.Minutes(g.Min);
            var pm = PlusMinus(g.PlusMinus);
            var result = g.Result == "W" ? "win" : "loss";
            return new GameLogItem(date, g.Matchup, g.Result, min,
                g.Pts.ToString(CultureInfo.InvariantCulture), StatFormat.Count(g.Reb),
                StatFormat.Count(g.Ast), pm,
                $"{date}, {g.Matchup}, {result}: {PerformanceScore.Spoken(g.Score)}, {(g.Min is null ? "" : $"{min} minutes, ")}{g.Pts} points{StatFormat.Spoken(g.Reb, "rebounds")}{StatFormat.Spoken(g.Ast, "assists")}{(g.PlusMinus is null ? "" : $", plus-minus {pm}")}",
                g.GameId, g.Score ?? double.NaN);
        }).ToList();

    private void RenderRecent()
    {
        var items = LogItems(ViewModel.RecentGames);
        RecentTitle.Text = items.Count == 1 ? "Latest game" : $"Latest {items.Count} games";
        RecentList.ItemsSource = items;
        RecentCard.Visibility = Visible(items.Count > 0);
    }

    private void RenderGameLog()
    {
        var items = LogItems(ViewModel.GameLog);
        LogList.ItemsSource = items;
        LogList.Visibility = Collapsed(items.Count == 0);
        NoLogText.Visibility = Visible(items.Count == 0 && !ViewModel.NotFound);
    }

    private static string PlusMinus(int? value) => value switch
    {
        null => StatFormat.Missing,
        > 0 and var v => "+" + v.ToString(CultureInfo.InvariantCulture),
        < 0 and var v => "−" + (-v).ToString(CultureInfo.InvariantCulture),
        _ => "0",
    };

    // ---- UI → view model ----

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (LogPanel == null || ShotsPanel == null || !ShowTab()) return; // still loading the XAML, or that tab is showing already
        _scroll.Cancel();
        _slim.ToContent(); // each tab starts at its top
        if (IsLoaded) Controls.Motion.Enter(Panels.First(p => p.Visibility == Visibility.Visible));
    }

    private FrameworkElement[] Panels => [OverviewPanel, CareerPanel, LogPanel, ShotsPanel];

    /// <summary>Shows the selected tab's panel; false when it was showing already.</summary>
    private bool ShowTab()
    {
        FrameworkElement panel = Tabs.SelectedItem == CareerTab ? CareerPanel : Tabs.SelectedItem == LogTab ? LogPanel : Tabs.SelectedItem == ShotsTab ? ShotsPanel : OverviewPanel;
        if (panel == ShotsPanel) Shots.Start();
        if (panel.Visibility == Visibility.Visible) return false;
        foreach (var p in Panels) p.Visibility = Visible(p == panel);
        return true;
    }

    private void LogSeasonBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSeasons || LogSeasonBox.SelectedItem is not string season) return;
        _scroll.Cancel();
        try { ViewModel.LogSeason = season; }
        catch (Exception ex)
        {
            ShowError("Couldn't show the game log", ex);
        }
    }

    private void SeasonBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSeasons || SeasonBox.SelectedItem is not string season) return;
        ViewModel.Season = season; // rebuilt from the games already read
    }

    private void ChartBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_showingChart || ChartBox.SelectedIndex < 0) return;
        _chart = ChartBox.SelectedIndex;
        RenderChart();
    }

    private void CareerBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) =>
        ViewModel.CareerPlayoffs = sender.SelectedItem == CareerPlayoffs;

    private void Bars_Open(object? sender, string gameId) => _navigator.Go("Game", gameId);

    private void High_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HighItem { High.GameId: var id }) _navigator.Go("Game", id);
    }

    /// <summary>The career list fills the viewport; its MinWidth makes the viewer scroll when the viewport is narrower.</summary>
    private void CareerScroll_SizeChanged(object sender, SizeChangedEventArgs e) => CareerList.Width = e.NewSize.Width;

    private void LogList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is GameLogItem { GameId.Length: > 0 } game) _navigator.Go("Game", game.GameId);
    }

    /// <summary>Eight tiles in one row or in two of four: seven and one would leave the last on its own.</summary>
    private void Tiles_SizeChanged(object sender, SizeChangedEventArgs e) => FitTiles();

    /// <summary>Rows of one length: twelve tiles with the ratings, eight without.</summary>
    private void FitTiles()
    {
        var wide = ViewModel.HasFigures ? 6 : 8;
        TilesLayout.MaximumRowsOrColumns = TilesRepeater.ActualWidth >= wide * 96 + (wide - 1) * 8 ? wide : 4;
    }

    private void Clutch_SizeChanged(object sender, SizeChangedEventArgs e) => ClutchLayout.MaximumRowsOrColumns = e.NewSize.Width >= 8 * 96 + 7 * 8 ? 8 : 4;

    /// <summary>The score sits in the middle of the header while there is room beside the name, and on a line of its own when there isn't.</summary>
    private void Header_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 1040;
        NameColumn.Width = narrow ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        ScoreColumn.Width = narrow ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        ScorePanel.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Grid.SetRow(ScorePanel, narrow ? 1 : 0);
        Grid.SetColumn(ScorePanel, narrow ? 0 : 2);
        Grid.SetColumnSpan(ScorePanel, narrow ? 4 : 1);
        ScorePanel.Margin = new Thickness(0, narrow ? 12 : 0, 0, 0);
        // In the narrowest windows the buttons go below too, so the name has the whole width.
        var tight = e.NewSize.Width < 640;
        Grid.SetColumnSpan(NamePanel, tight ? 3 : 1);
        Grid.SetRow(HeaderButtons, tight ? 2 : 0);
        Grid.SetColumn(HeaderButtons, tight ? 0 : 3);
        Grid.SetColumnSpan(HeaderButtons, tight ? 4 : 1);
        HeaderButtons.Margin = tight ? new Thickness(0, 12, 0, 0) : new Thickness(0, 0, 12, 0);
    }

    private void RenderStar()
    {
        var favourite = ViewModel.IsFavourite;
        SlimStarOutline.Visibility = StarOutline.Visibility = Collapsed(favourite);
        SlimStarFilled.Visibility = StarFilled.Visibility = Visible(favourite);
        var label = favourite ? "Remove from favourites" : "Add to favourites";
        foreach (var button in new[] { StarButton, SlimStarButton })
        {
            ToolTipService.SetToolTip(button, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
        }
    }

    /// <summary>The narrower the window, the less there is beside the tabs.</summary>
    private void SlimBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var width = e.NewSize.Width;
        SlimButtons.Visibility = Visible(width >= 860);
        SlimBadge.Visibility = Visible(width >= 680 && !double.IsNaN(SlimBadge.Score));
        SlimName.Visibility = Visible(width >= 560);
    }

    private void StarButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.ToggleFavourite();
            Controls.Motion.Pop(ReferenceEquals(sender, SlimStarButton) ? SlimStarIcon : StarIcon);
        }
        catch (Exception ex)
        {
            ShowError("Couldn't change favourites", ex);
        }
    }

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // False when Compare is full or already has this player: going there is still what was asked for.
            _compare.AddPlayer(ViewModel.PlayerId);
        }
        catch (Exception ex)
        {
            ShowError("Couldn't add the player to Compare", ex);
            return;
        }
        _navigator.Go("Compare");
    }
}
