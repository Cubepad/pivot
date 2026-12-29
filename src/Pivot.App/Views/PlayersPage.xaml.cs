using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.Core.StatSearch;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>The league's top players in a season, by performance score or any other stat.</summary>
public sealed partial class PlayersPage : Page, IPageState
{
    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private readonly ScrollRestore _scroll;
    private IReadOnlyList<string> _columns = [];
    private StatResult? _rendered;
    private StatQuery? _renderedQuery;
    private bool _renderQueued;
    private bool _left, _restored; // the page is kept between visits: seen before, and shown by Back or Forward
    private bool _show; // scroll to the marked player once the table is there
    private bool _filling; // the boxes are being set from the view model

    public PlayersViewModel ViewModel { get; }

    public PlayersPage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<PlayersViewModel>(); // transient: owned by this page
        _shell = services.GetRequiredService<ShellViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        HeaderRow.MinName = StatResultRow.NameWidth;
        _scroll = new ScrollRestore(() => ScrollRestore.Inside(PlayersList));
        foreach (var r in PlayersViewModel.Rankings) RankingBox.Items.Add(r.Label);
        foreach (var s in ViewModel.SeasonOptions) SeasonBox.Items.Add(s);
        foreach (var t in PlayersViewModel.GameTypes) TypeBox.Items.Add(t);
        foreach (var p in PlayersViewModel.Parts) PartBox.Items.Add(p);
        foreach (var p in PlayersViewModel.Positions) PositionBox.Items.Add(p.Label);
        FillBoxes();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += (_, _) =>
        {
            _shell.SyncDataChanged -= OnSyncDataChanged; // Loaded can repeat without an Unloaded in between
            _shell.SyncDataChanged += OnSyncDataChanged;
            if (_left && !_restored) // shown again, not by Back or Forward: start afresh
            {
                ViewModel.Reset();
                FillBoxes();
                _scroll.Request(0);
                _ = ViewModel.Load();
            }
            else if (ViewModel.Query is null && !ViewModel.Loading) _ = ViewModel.Load();
            _left = _restored = false;
            _scroll.TryApply();
        };
        Unloaded += (_, _) =>
        {
            _shell.SyncDataChanged -= OnSyncDataChanged;
            _left = true;
        };
    }

    /// <summary>From a stat card on a player's page: that stat and season, with the player marked.</summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is RankingLink link) ViewModel.Open(link);
        else if (ViewModel.Marked != 0) ViewModel.Reset();
        else return;
        _restored = _show = true; // no starting afresh in Loaded; going back restores its own choices after this
        _scroll.Request(0);
        FillBoxes();
        _ = ViewModel.Load();
    }

    /// <summary>During a sync, only until there is a table to show; then once more when it ends.</summary>
    private void OnSyncDataChanged(object? sender, EventArgs e)
    {
        if (!_shell.IsSyncing || ViewModel.Result is not { Rows.Count: > 0 }) _ = ViewModel.Load();
    }

    private sealed record State(PlayerRanking Ranking, string Season, string GameType, TeamChoice Team, PositionChoice Position, bool Totals, int Count, bool Clutch, double Scroll);

    public object? SaveState() =>
        new State(ViewModel.Ranking, ViewModel.Season, ViewModel.GameType, ViewModel.Team, ViewModel.Position, ViewModel.Totals, ViewModel.Count, ViewModel.Clutch, _scroll.Offset);

    public void RestoreState(object state)
    {
        if (state is not State s) return;
        (_restored, _show) = (true, false);
        (ViewModel.Ranking, ViewModel.Season, ViewModel.GameType) = (s.Ranking, s.Season, s.GameType);
        (ViewModel.Team, ViewModel.Position) = (s.Team, s.Position);
        (ViewModel.Totals, ViewModel.Count, ViewModel.Clutch) = (s.Totals, s.Count, s.Clutch);
        FillBoxes();
        _scroll.Request(s.Scroll);
        _ = ViewModel.Load();
    }

    // ---- View model → UI ----

    private void FillBoxes()
    {
        _filling = true;
        RankingBox.SelectedItem = ViewModel.Shown.Label; // points in a season without the stat
        SeasonBox.SelectedItem = ViewModel.Season;
        TypeBox.SelectedItem = ViewModel.GameType;
        PartBox.SelectedIndex = ViewModel.InClutch ? 1 : 0;
        PartBox.IsEnabled = ViewModel.CanClutch;
        PositionBox.SelectedItem = ViewModel.Position.Label;
        FillTeams();
        TotalsItem.IsEnabled = ViewModel.CanTotal;
        RegularsBox.IsChecked = ViewModel.RegularsOnly;
        ModeBar.SelectedItem = ViewModel.Totals && ViewModel.CanTotal ? TotalsItem : PerGameItem;
        _filling = false;
    }

    /// <summary>The teams are the season's, so they come with its table.</summary>
    private void FillTeams()
    {
        var was = _filling;
        _filling = true;
        if (!ReferenceEquals(TeamBox.ItemsSource, ViewModel.Teams)) TeamBox.ItemsSource = ViewModel.Teams;
        TeamBox.SelectedIndex = ViewModel.Teams.ToList().IndexOf(ViewModel.Team);
        _filling = was;
    }

    /// <summary>A load sets several properties in one go; render once after the batch.</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_renderQueued) return;
        _renderQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _renderQueued = false;
            Render();
        });
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void Render()
    {
        var vm = ViewModel;
        ErrorBar.Message = vm.Error ?? "";
        ErrorBar.IsOpen = !string.IsNullOrEmpty(vm.Error);
        var found = vm.Result is { Rows.Count: > 0 };
        TablePanel.Visibility = Visible(found);
        LoadingRing.IsActive = vm.Loading && !found;
        EmptyPanel.Visibility = Visible(!vm.Loading && !found && !ErrorBar.IsOpen);
        FillTeams();
        var narrowed = vm.Team != PlayersViewModel.AllTeams || vm.Position.Letter is not null;
        EmptyText.Text = narrowed ? "Nobody to rank here" : "No games to rank yet";
        EmptyHint.Text = narrowed ? "Pick another team, position or season." : "Pick another season or game type.";
        NoteText.Text = vm.Note;
        MoreButton.Visibility = Visible(vm.CanShowMore);
        FewerButton.Visibility = Visible(vm.CanShowFewer);
        if (!found || ReferenceEquals(_rendered, vm.Result)) return;
        var same = vm.Result!.SameAs(_rendered) && Equals(_renderedQuery, vm.Query); // read again with nothing new: the table stays
        (_rendered, _renderedQuery) = (vm.Result, vm.Query);
        if (!same)
        {
            _columns = [];
            ShowRows();
        }
        _scroll.TryApply();
        if (!_show || vm.Loading) return;
        _show = false;
        // After the layout: the table's first width can change its columns, and with them all its rows.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            var rows = PlayersList.Items.OfType<StatResultItem>().ToList();
            var mine = rows.FindIndex(i => i.Marked);
            if (mine >= 0) PlayersList.ScrollIntoView(rows[Math.Min(mine + 4, rows.Count - 1)]); // with those around them
        });
    }

    /// <summary>Builds the header and rows for the columns that fit. Called again when the width changes that.</summary>
    private void ShowRows()
    {
        if (_rendered is not { } result || ViewModel.Query is not { } query) return;
        var asked = new HashSet<string> { query.Sort };
        var width = TablePanel.ActualWidth > 0 ? TablePanel.ActualWidth : ActualWidth > 0 ? ActualWidth - 64 : 1200;
        var columns = StatResultRow.Fit(result.Columns, asked, width - 24);
        if (columns.SequenceEqual(_columns)) return;
        _columns = columns;
        StatResultRow.FillHeader(HeaderRow, query, columns, stat => _ = Rank(stat));
        PlayersList.ItemsSource = result.Rows.Select(r => new StatResultItem(r, query, columns, asked, r.PlayerId != 0 && r.PlayerId == ViewModel.Marked)).ToList();
    }

    private void TablePanel_SizeChanged(object sender, SizeChangedEventArgs e) => ShowRows();

    // ---- UI → view model and navigation ----

    private async Task Rank(string stat)
    {
        var load = ViewModel.RankBy(stat);
        FillBoxes();
        await load;
    }

    private void RankingBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && RankingBox.SelectedIndex >= 0) _ = Rank(PlayersViewModel.Rankings[RankingBox.SelectedIndex].Stat);
    }

    private void SeasonBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || SeasonBox.SelectedItem is not string season) return;
        ViewModel.Season = season;
        FillBoxes();
        _ = ViewModel.Load();
    }

    private void TypeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || TypeBox.SelectedItem is not string type) return;
        ViewModel.GameType = type;
        _ = ViewModel.Load();
    }

    private void PartBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || PartBox.SelectedIndex < 0) return;
        ViewModel.Clutch = PartBox.SelectedIndex == 1;
        FillBoxes(); // the clutch has no performance score or ratings
        _ = ViewModel.Load();
    }

    private void TeamBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || TeamBox.SelectedItem is not TeamChoice team) return;
        ViewModel.Team = team;
        _ = ViewModel.Load();
    }

    private void PositionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || PositionBox.SelectedIndex < 0) return;
        ViewModel.Position = PlayersViewModel.Positions[PositionBox.SelectedIndex];
        _ = ViewModel.Load();
    }

    private void ModeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_filling || ViewModel.Totals == (sender.SelectedItem == TotalsItem)) return;
        ViewModel.Totals = sender.SelectedItem == TotalsItem;
        _ = ViewModel.Load();
    }

    private void RegularsBox_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.RegularsOnly = RegularsBox.IsChecked == true;
        _ = ViewModel.Load();
    }

    private void More_Click(object sender, RoutedEventArgs e) => _ = ViewModel.ShowMore();

    private void Fewer_Click(object sender, RoutedEventArgs e) => _ = ViewModel.ShowFewer();

    private void Player_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StatResultItem { Row.PlayerId: var id }) _navigator.Go("Player", id);
    }
}
