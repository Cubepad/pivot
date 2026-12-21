using System.Collections.ObjectModel;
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
using Pivot.Core.Data;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>The saved-comparisons card on Home: the newest few, or the empty text.</summary>
public sealed record SavedBoard(IReadOnlyList<SavedItem> Items, string EmptyText, Visibility ListVisibility, Visibility EmptyVisibility)
{
    public bool SameAs(SavedBoard other) => Items.SequenceEqual(other.Items) && EmptyText == other.EmptyText
        && ListVisibility == other.ListVisibility && EmptyVisibility == other.EmptyVisibility;
}

/// <summary>Picks the card template for an item of Home's standings-and-saved grid.</summary>
public sealed partial class HomeBoardTemplateSelector : DataTemplateSelector
{
    public DataTemplate? StandingsTemplate { get; set; }

    public DataTemplate? SavedTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is SavedBoard ? SavedTemplate : StandingsTemplate;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

public sealed partial class HomePage : Page
{
    private const string FavouriteSuffix = ", favourite";
    private const double FavouriteTintOpacity = 0.12;

    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private readonly Func<PivotDb> _openDb;
    private readonly CompareViewModel _compare;
    /// <summary>The standings tables, then the saved card; items are replaced one by one so unchanged cards stay.</summary>
    private readonly ObservableCollection<object> _boards = new();
    // The lists the card grids show; replaced only when their games change, otherwise updated in place.
    private List<GameListItem> _yourTeams = [];
    private List<GameListItem> _results = [];
    private List<GameListItem> _today = [];
    private bool _stopped;

    public HomeViewModel ViewModel { get; }

    public HomePage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page.
        ViewModel = services.GetRequiredService<HomeViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        _openDb = services.GetRequiredService<Func<PivotDb>>();
        _compare = services.GetRequiredService<CompareViewModel>();
        InitializeComponent();
        BoardsList.ItemsSource = _boards;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The highlight brushes are picked against the theme's background: rebuild them when it changes.
        ActualThemeChanged += (_, _) =>
        {
            RefreshCardHighlights();
            RefreshStandingHighlights();
        };

        // The shell outlives this page: listen for finished syncs only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
            if (_stopped) // unloaded and shown again: the pass was cancelled
            {
                _stopped = false;
                StartLoad();
            }
        };
        Unloaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted;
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

    private void StartLoad() => _ = ViewModel.Load(); // never faults: failures land in ErrorMessage

    public static string Record(int wins, int losses) => $"{wins}-{losses}";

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
            case nameof(HomeViewModel.Saved):
            case nameof(HomeViewModel.SavedEmpty):
                RenderBoards();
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
        RenderBoards();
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
        ShowCards(TodayList, ref _today, ViewModel.Today);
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
                if (list.TryGetElement(i) is GameCard card)
                {
                    card.Game = items[i];
                    card.HighlightBrush = Highlight(items[i]);
                }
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

    /// <summary>A favourite's game is outlined in that favourite's colour.</summary>
    private Brush? Highlight(GameListItem item) =>
        item.HighlightTeamId != 0 ? TeamBrushes.Visible(item.HighlightTeamId, item.Season, ActualTheme) : null;

    private void GameList_ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element is GameCard card && sender.ItemsSourceView?.GetAt(args.Index) is GameListItem item)
            card.HighlightBrush = Highlight(item);
    }

    private void RefreshCardHighlights()
    {
        RefreshCardHighlights(YourTeamsList, _yourTeams);
        RefreshCardHighlights(ResultsList, _results);
        RefreshCardHighlights(TodayList, _today);
    }

    private void RefreshCardHighlights(ItemsRepeater list, List<GameListItem> shown)
    {
        for (var i = 0; i < shown.Count; i++)
            if (list.TryGetElement(i) is GameCard card) card.HighlightBrush = Highlight(shown[i]);
    }

    /// <summary>The standings tables, then the saved card; only the cards whose content changed are replaced.</summary>
    private void RenderBoards()
    {
        var showSaved = !ViewModel.SavedEmpty;
        var wanted = new List<object>(ViewModel.Standings)
        {
            new SavedBoard(ViewModel.Saved, HomeViewModel.NoSavedText,
                showSaved ? Visibility.Visible : Visibility.Collapsed,
                ViewModel.IsLoaded && !showSaved ? Visibility.Visible : Visibility.Collapsed),
        };
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i >= _boards.Count) _boards.Add(wanted[i]);
            else if (!SameBoard(_boards[i], wanted[i])) _boards[i] = wanted[i];
        }
        while (_boards.Count > wanted.Count) _boards.RemoveAt(_boards.Count - 1);

        StandingsEmptyText.Text = HomeViewModel.NoStandingsText;
        StandingsEmptyText.Visibility = ViewModel.IsLoaded && ViewModel.StandingsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool SameBoard(object a, object b) => (a, b) switch
    {
        (HomeStandings x, HomeStandings y) => x.Conference == y.Conference && x.Rows.SequenceEqual(y.Rows),
        (SavedBoard x, SavedBoard y) => x.SameAs(y),
        _ => false,
    };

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
        for (var i = 0; i < _boards.Count; i++)
        {
            if (BoardsList.TryGetElement(i) is not Card { Content: Panel panel }) continue;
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

    // ---- UI → navigation ----

    private void GameCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is GameCard { Game: { } game }) _navigator.Go("Game", game.GameId);
    }

    /// <summary>The preview wants a flow: fetch it. The updated item reaches the card through the render methods.</summary>
    private void GameCard_FlowWanted(object? sender, string gameId) => _ = ViewModel.RequestFlow(gameId);

    private void Standing_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StandingRowVm { TeamId: not 0 } row) _navigator.Go("Team", new TeamRef(row.TeamId, row.Season));
    }

    /// <summary>Opens the comparison the way the Saved page does: loads it into Compare, then goes there.</summary>
    private void Saved_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not SavedItem item) return;
        try
        {
            SavedComparison? saved;
            using (var db = _openDb()) saved = db.GetSavedComparisons().FirstOrDefault(s => s.Id == item.Id);
            if (saved == null) { StartLoad(); return; } // deleted elsewhere: refresh
            _compare.Load(saved);
        }
        catch (Exception ex)
        {
            ErrorBar.Title = $"Couldn't open \u201c{item.Name}\u201d";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
            return;
        }
        _navigator.Go("Compare");
    }

    private void BrowseTeams_Click(object sender, RoutedEventArgs e) => _navigator.Go("Teams");

    private void SeeGames_Click(object sender, RoutedEventArgs e) => _navigator.Go("Games", ViewModel.ResultsDate);

    private void SeeStandings_Click(object sender, RoutedEventArgs e) => _navigator.Go("Standings");

    private void SeeSaved_Click(object sender, RoutedEventArgs e) => _navigator.Go("Saved");
}
