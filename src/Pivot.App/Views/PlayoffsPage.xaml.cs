using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core.Playoffs;
using Pivot.Core.StatSearch;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;
using Windows.UI.Text;

namespace Pivot.App.Views;

/// <summary>One game of the opened series: "Game 3", "11 Jun", "OKC 107", "IND 116" and the series after it.</summary>
public sealed record SeriesGameItem(string GameId, string Number, string Date, string Away, string Home, FontWeight AwayWeight, FontWeight HomeWeight, string Series)
{
    public override string ToString() => $"{Number}, {Date}: {Away} at {Home}" + (Series.Length > 0 ? $", {Series}" : "");
}

/// <summary>One of the opened series' best players.</summary>
public sealed record PerformerItem(SeriesPerformer Row)
{
    public string Line => string.Create(CultureInfo.CurrentCulture, $"{Row.TeamAbbr} · {Row.Pts:0.0} PTS · {Row.Reb:0.0} REB · {Row.Ast:0.0} AST");
    public override string ToString() => $"{Row.Name}, {Row.TeamAbbr}: {Core.Scores.PerformanceScore.SpokenAverage(Row.Score)}, {Row.Pts:0.0} points, {Row.Reb:0.0} rebounds, {Row.Ast:0.0} assists";
}

/// <summary>The playoffs of any season: the bracket with one series opened, the leaders, and every champion.</summary>
public sealed partial class PlayoffsPage : Page, IPageState
{
    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private readonly ScrollRestore _scroll;
    private bool _filling; // the boxes and tabs are being set from code
    private StatResult? _renderedLeaders;
    private IReadOnlyList<string> _columns = [];

    public PlayoffsViewModel ViewModel { get; }

    public PlayoffsPage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<PlayoffsViewModel>(); // transient: owned by this page
        _shell = services.GetRequiredService<ShellViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        HeaderRow.MinName = StatResultRow.NameWidth;
        _scroll = new ScrollRestore(() => PageScroll);
        foreach (var r in PlayersViewModel.Rankings) RankingBox.Items.Add(r.Label);
        _filling = true;
        Tabs.SelectedItem = BracketTab;
        RankingBox.SelectedIndex = 0;
        _filling = false;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
            // The leaders and champions arrive later; an empty tab would use up the offset. Each applies it on arrival.
            if (Tabs.SelectedItem == BracketTab || (Tabs.SelectedItem == LeadersTab ? ViewModel.Leaders is not null : ViewModel.Champions.Count > 0)) _scroll.TryApply();
        };
        Unloaded += (_, _) => _shell.SyncCompleted -= OnSyncCompleted;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Load(null);
        ShowTab();
    }

    private sealed record State(string? Tab, string Season, int Round, string Conference, int Slot, int Ranking, bool CupOpen, double Scroll);

    public object? SaveState() => new State(Tabs.SelectedItem?.Name, ViewModel.Season, ViewModel.Selected?.Round ?? -1, ViewModel.Selected?.Conference ?? "",
        ViewModel.Selected?.Slot ?? 0, RankingBox.SelectedIndex, CupExpander.IsExpanded, _scroll.Offset);

    /// <summary>Called after OnNavigatedTo, whose load is synchronous.</summary>
    public void RestoreState(object state)
    {
        if (state is not State s) return;
        Load(s.Season);
        try { ViewModel.Select(s.Round, s.Conference, s.Slot); }
        catch (Exception ex) { ShowError(ex.Message); }
        _filling = true;
        if (s.Ranking >= 0) RankingBox.SelectedIndex = s.Ranking;
        if (Tabs.Items.FirstOrDefault(i => i.Name == s.Tab) is { } tab) Tabs.SelectedItem = tab;
        _filling = false;
        CupExpander.IsExpanded = s.CupOpen;
        if (s.Ranking >= 0) ViewModel.LeaderRanking = PlayersViewModel.Rankings[s.Ranking];
        ShowTab();
        _scroll.Request(s.Scroll);
    }

    private void Load(string? season)
    {
        try { ViewModel.Load(season); }
        catch (Exception ex) { ShowError(ex.Message); }
        _filling = true;
        if (!ReferenceEquals(SeasonBox.ItemsSource, ViewModel.SeasonOptions)) SeasonBox.ItemsSource = ViewModel.SeasonOptions;
        SeasonBox.SelectedItem = ViewModel.SeasonOptions.Contains(ViewModel.Season) ? ViewModel.Season : null;
        _filling = false;
    }

    /// <summary>Raised on the UI thread: new results may be playoff games.</summary>
    private void OnSyncCompleted(object? sender, EventArgs e)
    {
        Load(null);
        ShowTab();
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }

    // ---- View model → UI ----

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayoffsViewModel.Bracket):
                Bracket.Show(ViewModel.Bracket);
                ProjectionText.Visibility = Visible(ViewModel.Bracket is { Projected: true });
                break;
            case nameof(PlayoffsViewModel.Selected):
                RenderSeries();
                break;
            case nameof(PlayoffsViewModel.Leaders):
                RenderLeaders();
                _scroll.TryApply();
                break;
            case nameof(PlayoffsViewModel.LeadersLoading):
                RenderMessage();
                break;
            case nameof(PlayoffsViewModel.Champions):
                CupList.ItemsSource = ViewModel.CupWinners; // read together
                CupExpander.Visibility = Visible(ViewModel.CupWinners.Count > 0);
                ChampionsRepeater.ItemsSource = ViewModel.Champions;
                RenderMessage();
                _scroll.TryApply();
                break;
            case nameof(PlayoffsViewModel.Error):
                if (ViewModel.Error is { } error) ShowError(error);
                else ErrorBar.IsOpen = false;
                break;
        }
    }

    /// <summary>Shows the selected tab's panel and loads what it needs.</summary>
    private void ShowTab()
    {
        var tab = Tabs.SelectedItem;
        BracketPanel.Visibility = Visible(tab == BracketTab);
        LeadersPanel.Visibility = Visible(tab == LeadersTab);
        ChampionsPanel.Visibility = Visible(tab == ChampionsTab);
        SeasonBox.Visibility = Visible(tab != ChampionsTab);
        RankingBox.Visibility = Visible(tab == LeadersTab);
        if (tab == LeadersTab) _ = ViewModel.LoadLeaders();
        if (tab == ChampionsTab) _ = ViewModel.LoadChampions();
        RenderMessage();
    }

    private void RenderMessage()
    {
        var tab = Tabs.SelectedItem;
        MessageText.Text =
            tab == BracketTab && ViewModel.Bracket is null ? "No playoff games yet"
            : tab == LeadersTab && !ViewModel.LeadersLoading && ViewModel.Leaders is not { Rows.Count: > 0 } ? "No playoff games this season yet"
            : "";
        MessageText.Visibility = Visible(MessageText.Text.Length > 0);
        LeadersHeader.Visibility = LeadersList.Visibility = LeadersNote.Visibility = Visible(ViewModel.Leaders is { Rows.Count: > 0 });
    }

    private void RenderSeries()
    {
        Bracket.Select(ViewModel.Selected is { Games.Count: > 0 } open ? open : null);
        SeriesPanel.Visibility = Visible(ViewModel.Selected is { Games.Count: > 0 });
        if (ViewModel.Selected is not { Top: { } top, Bottom: { } bottom } s) return;
        SeriesRound.Text = $"{s.Season} · {s.Title}";
        SeriesTitle.Text = s.Summary(names: true);

        var items = new List<SeriesGameItem>();
        var (topWins, bottomWins) = (0, 0);
        foreach (var g in s.Games)
        {
            var played = g is { HomePts: not null, AwayPts: not null };
            var homeWon = played && g.HomePts > g.AwayPts;
            var after = "";
            if (played)
            {
                if ((homeWon ? g.HomeTeamId : g.AwayTeamId) == top.TeamId) topWins++;
                else bottomWins++;
                var (most, least) = (Math.Max(topWins, bottomWins), Math.Min(topWins, bottomWins));
                after = most == least ? $"Tied {most}–{least}" : $"{(topWins > bottomWins ? top : bottom).Abbr} {(most >= s.Needed ? "win" : "lead")} {most}–{least}";
            }
            string Side(int id, int? pts) => (id == top.TeamId ? top : bottom).Abbr + (played ? $" {pts}" : "");
            items.Add(new SeriesGameItem(g.GameId, $"Game {items.Count + 1}", g.Date.ToString("d MMM", CultureInfo.CurrentCulture),
                Side(g.AwayTeamId, g.AwayPts), Side(g.HomeTeamId, g.HomePts),
                played && !homeWon ? FontWeights.SemiBold : FontWeights.Normal, homeWon ? FontWeights.SemiBold : FontWeights.Normal, after));
        }
        GamesList.ItemsSource = items;
        PerformersList.ItemsSource = ViewModel.Performers.Select(p => new PerformerItem(p)).ToList();
    }

    private void RenderLeaders()
    {
        if (ViewModel.Leaders is { Rows.Count: > 0 } result && !ReferenceEquals(_renderedLeaders, result))
        {
            LeadersNote.Text = $"Averages of players with at least {result.MinGames} playoff {(result.MinGames == 1 ? "game" : "games")}";
            _renderedLeaders = result;
            _columns = [];
            ShowRows();
        }
        RenderMessage();
    }

    /// <summary>Builds the header and rows for the columns that fit. Called again when the width changes that.</summary>
    private void ShowRows()
    {
        if (_renderedLeaders is not { } result || ViewModel.LeadersQuery is not { } query) return;
        var asked = new HashSet<string> { query.Sort };
        var width = LeadersPanel.ActualWidth > 0 ? LeadersPanel.ActualWidth : ActualWidth > 0 ? ActualWidth - 64 : 1200;
        var columns = StatResultRow.Fit(result.Columns, asked, width - 24);
        if (columns.SequenceEqual(_columns)) return;
        _columns = columns;
        StatResultRow.FillHeader(HeaderRow, query, columns, stat =>
        {
            // A column that isn't a ranking does nothing; the box's change loads the rest.
            if (PlayersViewModel.Rankings.ToList().FindIndex(r => r.Stat == stat) is >= 0 and var index) RankingBox.SelectedIndex = index;
        });
        LeadersList.ItemsSource = result.Rows.Select(r => new StatResultItem(r, query, columns, asked)).ToList();
    }

    private void LeadersPanel_SizeChanged(object sender, SizeChangedEventArgs e) => ShowRows();

    // ---- UI → view model and navigation ----

    private void SeasonBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || SeasonBox.SelectedItem is not string season) return;
        _scroll.Cancel();
        Load(season);
        ShowTab();
    }

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_filling || ChampionsPanel is null) return;
        var shown = BracketPanel.Visibility == Visibility.Visible ? BracketTab : LeadersPanel.Visibility == Visibility.Visible ? LeadersTab : ChampionsTab;
        if (shown == Tabs.SelectedItem) return; // the bar raises this again when it loads
        _scroll.Cancel();
        PageScroll.ChangeView(null, 0, null, true);
        ShowTab();
        if (IsLoaded) Motion.Enter(new FrameworkElement[] { BracketPanel, LeadersPanel, ChampionsPanel }.First(p => p.Visibility == Visibility.Visible));
    }

    private void RankingBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || RankingBox.SelectedIndex < 0) return;
        ViewModel.LeaderRanking = PlayersViewModel.Rankings[RankingBox.SelectedIndex];
        _ = ViewModel.LoadLeaders();
    }

    private void Bracket_Open(object? sender, PlayoffSeries series)
    {
        if (series is { Games.Count: 0, Top: { } top, Bottom: { } bottom }) // nothing played: how the two compare
        {
            _navigator.Go("TeamCompare", new TeamPair(top.TeamId, bottom.TeamId, series.Season));
            return;
        }
        try { ViewModel.Select(series.Round, series.Conference, series.Slot); }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            return;
        }
        if (SeriesPanel.Visibility != Visibility.Visible) return;
        SeriesPanel.UpdateLayout();
        SeriesPanel.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = Motion.Enabled });
    }

    private void Game_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SeriesGameItem { GameId: var id }) _navigator.Go("Game", id);
    }

    private void Performer_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PerformerItem { Row.PlayerId: var id }) _navigator.Go("Player", id);
    }

    private void Leader_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StatResultItem { Row.PlayerId: var id }) _navigator.Go("Player", id);
    }

    private void Cup_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CupRow { GameId: var id }) _navigator.Go("Game", id);
    }

    private void Champion_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ChampionCard { Item.Season: var season }) return;
        Load(season);
        Tabs.SelectedItem = BracketTab;
    }
}
