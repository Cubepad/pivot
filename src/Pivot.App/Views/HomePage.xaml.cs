using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core.Injuries;
using Pivot.Core.Teams;
using Pivot.Core.Live;
using Pivot.Core.Players;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

public sealed partial class HomePage : Page
{
    private const string FavouriteSuffix = ", favourite";
    private const double FavouriteTintOpacity = 0.12;

    private readonly ShellViewModel _shell;
    private readonly LiveScores _live;
    private readonly Navigator _navigator;
    private readonly InjuryService _injuries;
    // The lists the card grids show; replaced only when their games change, otherwise updated in place.
    private List<GameListItem> _yourTeams = [];
    private List<GameListItem> _results = [];
    private List<GameListItem> _today = [];
    private bool _stopped;
    private bool _allToday, _allInjuries; // asked for more than the first few
    private const int FirstInjuries = 6;

    public HomeViewModel ViewModel { get; }

    public HomePage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page.
        ViewModel = services.GetRequiredService<HomeViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _live = services.GetRequiredService<LiveScores>();
        _navigator = services.GetRequiredService<Navigator>();
        _injuries = services.GetRequiredService<InjuryService>();
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The highlight brushes are picked against the theme's background: rebuild them when it changes.
        ActualThemeChanged += (_, _) => RefreshStandingHighlights();

        // The shell outlives this page: listen for finished syncs and live scores only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
            _live.Changed -= OnLiveChanged;
            _live.Changed += OnLiveChanged;
            _injuries.Changed -= OnInjuriesChanged;
            _injuries.Changed += OnInjuriesChanged;
            _ = _injuries.RefreshAsync(); // never faults
            ViewModel.ShowLive(); // what changed while the page was away
            if (_stopped) // unloaded and shown again: the pass was cancelled
            {
                _stopped = false;
                StartLoad();
            }
        };
        Unloaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted;
            _live.Changed -= OnLiveChanged;
            _injuries.Changed -= OnInjuriesChanged;
            _stopped = true;
            ViewModel.Cancel();
        };
        RenderAll();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        StartLoad();
    }

    /// <summary>Raised on the UI thread (ShellViewModel dispatches it).</summary>
    private void OnSyncCompleted(object? sender, EventArgs e) => StartLoad();

    private void OnLiveChanged(object? sender, EventArgs e) => ViewModel.ShowLive();

    private void OnInjuriesChanged(object? sender, EventArgs e)
    {
        try { ViewModel.RefreshInjuries(); }
        catch (Exception ex) { App.Log(ex, "Reading the injuries failed"); }
    }

    private void StartLoad() => _ = ViewModel.Load(); // never faults: failures land in ErrorMessage

    public static string Record(int wins, int losses) => WinLoss.Text(wins, losses);

    public static string StandingsName(string conference) => conference + " standings";

    // ---- View model → UI ----

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(HomeViewModel.DateText):
            case nameof(HomeViewModel.Headline):
                RenderHeader();
                break;
            case nameof(HomeViewModel.YourTeams):
            case nameof(HomeViewModel.HasFavourites):
                RenderYourTeams();
                break;
            case nameof(HomeViewModel.Results):
            case nameof(HomeViewModel.ResultsDate):
            case nameof(HomeViewModel.ResultsEmpty):
                RenderResults();
                break;
            case nameof(HomeViewModel.Today):
                RenderToday();
                break;
            case nameof(HomeViewModel.Standings):
            case nameof(HomeViewModel.StandingsEmpty):
                RenderStandings();
                break;
            case nameof(HomeViewModel.YourPlayers):
                RenderYourPlayers();
                break;
            case nameof(HomeViewModel.Injuries):
                RenderInjuries();
                break;
            case nameof(HomeViewModel.OnThisDay):
                RenderOnThisDay();
                break;
            case nameof(HomeViewModel.Milestones):
                RenderMilestones();
                break;
            case nameof(HomeViewModel.Favourites):
                RefreshStandingHighlights();
                break;
            case nameof(HomeViewModel.ErrorMessage):
                RenderError();
                break;
            case nameof(HomeViewModel.IsLoaded):
                RenderAll(); // the empty texts and the favourites prompt may show from now on
                break;
        }
    }

    private void RenderAll()
    {
        RenderHeader();
        RenderYourTeams();
        RenderResults();
        RenderToday();
        RenderStandings();
        RenderYourPlayers();
        RenderInjuries();
        RenderMilestones();
        RenderOnThisDay();
        RenderError();
    }

    private void RenderHeader()
    {
        DateTextBlock.Text = ViewModel.DateText;
        HeadlineText.Text = ViewModel.Headline;
    }

    private void RenderYourTeams()
    {
        ShowCards(YourTeamsList, ref _yourTeams, ViewModel.YourTeams);
        var prompt = ViewModel.IsLoaded && !ViewModel.HasFavourites;
        FavouritesPrompt.Visibility = prompt ? Visibility.Visible : Visibility.Collapsed;
        YourTeamsList.Visibility = _yourTeams.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        // Favourites without any game yet: no section at all.
        YourTeamsSection.Visibility = prompt || _yourTeams.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderResults()
    {
        ShowCards(ResultsList, ref _results, ViewModel.Results);
        ResultsList.Visibility = _results.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ResultsEmptyText.Text = HomeViewModel.NoResultsText;
        ResultsEmptyText.Visibility = ViewModel.IsLoaded && ViewModel.ResultsEmpty ? Visibility.Visible : Visibility.Collapsed;
        ResultsTitle.Text = ViewModel.ResultsDate is { } d
            ? $"Latest results \u2014 {d.ToString("d MMM", CultureInfo.CurrentCulture)}"
            : "Latest results";
    }

    private void RenderToday()
    {
        var all = ViewModel.Today;
        var first = HomeViewModel.First(all);
        ShowCards(TodayList, ref _today, _allToday ? all : first);
        TodayMore.Visibility = first.Count < all.Count ? Visibility.Visible : Visibility.Collapsed;
        TodayMore.Content = _allToday ? "Show fewer" : $"Show all {all.Count}";
        AutomationProperties.SetName(TodayMore, _allToday ? "Show fewer of today's games" : $"Show all {all.Count} of today's games");
        TodaySection.Visibility = _today.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Brings a card grid to <paramref name="source"/> touching as little as possible: with the same games in the same
    /// order (a fetched flow, a refreshed score), each changed card gets its new item in place, so it keeps its hover,
    /// pending preview, focus and surface instead of being recreated (and fading in again). Otherwise the list is replaced.
    /// </summary>
    private void ShowCards(ItemsRepeater list, ref List<GameListItem> shown, IReadOnlyList<GameListItem> source)
    {
        var items = source.ToList();
        if (SameGames(shown, items) && ReferenceEquals(list.ItemsSource, shown))
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (Equals(shown[i], items[i])) continue;
                shown[i] = items[i];
                if (list.TryGetElement(i) is GameCard card) card.Game = items[i];
            }
            return;
        }
        shown = items;
        list.ItemsSource = items;
    }

    private static bool SameGames(List<GameListItem> a, List<GameListItem> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
            if (a[i].GameId != b[i].GameId) return false;
        return true;
    }

    private void RenderStandings()
    {
        ShowTable(FirstTable, 0);
        ShowTable(SecondTable, 1);
        StandingsEmptyText.Text = HomeViewModel.NoStandingsText;
        StandingsEmptyText.Visibility = ViewModel.IsLoaded && ViewModel.StandingsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows a conference in its own fixed place; an unchanged table is left alone.</summary>
    private void ShowTable(ContentControl place, int index)
    {
        var table = index < ViewModel.Standings.Count && ViewModel.Standings[index].Rows.Count > 0 ? ViewModel.Standings[index] : null;
        place.Visibility = table is null ? Visibility.Collapsed : Visibility.Visible;
        if (table is null || place.Content is HomeStandings shown && shown.Conference == table.Conference && shown.Rows.SequenceEqual(table.Rows)) return;
        place.Content = table;
    }

    private void RenderYourPlayers()
    {
        var players = ViewModel.YourPlayers;
        if (YourPlayersList.ItemsSource is not IReadOnlyList<SavedPerformance> shown || !shown.SequenceEqual(players)) YourPlayersList.ItemsSource = players;
        PlayersPrompt.Visibility = !ViewModel.HasFavouritePlayers ? Visibility.Visible : Visibility.Collapsed;
        YourPlayersList.Visibility = players.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        YourPlayersSection.Visibility = ViewModel.IsLoaded && (players.Count > 0 || !ViewModel.HasFavouritePlayers) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderInjuries()
    {
        var all = ViewModel.Injuries;
        var few = all.Count > FirstInjuries + 1; // one more is no reason for a button
        var shown = few && !_allInjuries ? all.Take(FirstInjuries).ToList() : all;
        if (InjuriesList.ItemsSource is not IReadOnlyList<InjuryItem> before || !before.SequenceEqual(shown)) InjuriesList.ItemsSource = shown;
        InjuriesMore.Visibility = few ? Visibility.Visible : Visibility.Collapsed;
        InjuriesMore.Content = _allInjuries ? "Show fewer" : $"Show all {all.Count}";
        AutomationProperties.SetName(InjuriesMore, _allInjuries ? "Show fewer injuries" : $"Show all {all.Count} injuries");
        InjuriesSection.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InjuriesMore_Click(object sender, RoutedEventArgs e)
    {
        _allInjuries = !_allInjuries;
        RenderInjuries();
    }

    private void RenderOnThisDay()
    {
        var best = ViewModel.OnThisDay;
        if (OnThisDayList.ItemsSource is not IReadOnlyList<SavedPerformance> shown || !shown.SequenceEqual(best)) OnThisDayList.ItemsSource = best;
        OnThisDaySection.Visibility = best.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderMilestones()
    {
        var milestones = ViewModel.Milestones;
        if (MilestonesList.ItemsSource is not IReadOnlyList<Milestone> shown || !shown.SequenceEqual(milestones)) MilestonesList.ItemsSource = milestones;
        MilestonesSection.Visibility = milestones.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StandingRows_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.ItemContainer is not { } container || args.Item is not StandingRowVm row) return;
        ApplyFavourite(container, row);
    }

    /// <summary>A favourite's row: a 3 px bar and a faint tint in its colour, and ", favourite" in its accessible name.</summary>
    private void ApplyFavourite(SelectorItem container, StandingRowVm row)
    {
        if (container.ContentTemplateRoot is not Grid { Children: [Border bar, ..] } root) return;
        if (row.TeamId != 0 && ViewModel.Favourites.Contains(row.TeamId))
        {
            var brush = TeamBrushes.Visible(row.TeamId, row.Season, ActualTheme);
            bar.Background = brush;
            bar.Visibility = Visibility.Visible;
            root.Background = new SolidColorBrush(brush.Color) { Opacity = FavouriteTintOpacity };
            AutomationProperties.SetName(container, row + FavouriteSuffix);
        }
        else
        {
            bar.ClearValue(Border.BackgroundProperty);
            bar.Visibility = Visibility.Collapsed;
            root.ClearValue(Panel.BackgroundProperty);
            container.ClearValue(AutomationProperties.NameProperty); // back to the row's ToString()
        }
    }

    /// <summary>Re-applies the favourite rows of every shown table (a theme change, or the favourites changed).</summary>
    private void RefreshStandingHighlights()
    {
        foreach (var place in new[] { FirstTable, SecondTable })
        {
            if (place.ContentTemplateRoot is not Card { Content: Panel panel }) continue;
            foreach (var list in panel.Children.OfType<ListView>())
                for (var j = 0; j < list.Items.Count; j++)
                    if (list.ContainerFromIndex(j) is SelectorItem container && list.Items[j] is StandingRowVm row)
                        ApplyFavourite(container, row);
        }
    }

    private void RenderError()
    {
        if (ViewModel.ErrorMessage is { } message)
        {
            ErrorBar.Title = "Couldn't load Home";
            ErrorBar.Message = message;
            ErrorBar.IsOpen = true;
        }
        else ErrorBar.IsOpen = false;
    }

    private void TodayMore_Click(object sender, RoutedEventArgs e)
    {
        _allToday = !_allToday;
        RenderToday();
    }

    // ---- UI → navigation ----

    private void GameCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is GameCard { Game: { } game }) _navigator.Go("Game", game.GameId);
    }

    /// <summary>The preview wants a flow: fetch it. The updated item reaches the card through the render methods.</summary>
    private void GameCard_FlowWanted(object? sender, FlowWantedEventArgs e) => e.Result = ViewModel.RequestFlow(e.GameId);

    private void Standing_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StandingRowVm { TeamId: not 0 } row) _navigator.Go("Team", new TeamRef(row.TeamId, row.Season));
    }

    private void BrowseTeams_Click(object sender, RoutedEventArgs e) => _navigator.Go("Teams");

    private void BrowsePlayers_Click(object sender, RoutedEventArgs e) => _navigator.Go("Players");

    private void SeeGames_Click(object sender, RoutedEventArgs e) => _navigator.Go("Games", ViewModel.ResultsDate);

    private void SeeStandings_Click(object sender, RoutedEventArgs e) => _navigator.Go("Standings");
}
