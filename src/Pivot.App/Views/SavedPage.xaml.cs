using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core.Data;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>Everything the user kept: favourite teams and players, performances, games and comparisons.</summary>
public sealed partial class SavedPage : Page, IPageState
{
    private readonly Func<PivotDb> _openDb;
    private readonly CompareViewModel _compare;
    private readonly Navigator _navigator;
    private readonly SavedMarks _marks;
    private readonly ScrollRestore _scroll;
    private Action? _undo;
    private bool _ready; // the lists have been read and drawn once; the page is kept between visits

    public SavedViewModel ViewModel { get; }

    public SavedPage()
    {
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<SavedViewModel>();
        _openDb = services.GetRequiredService<Func<PivotDb>>();
        _compare = services.GetRequiredService<CompareViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        _marks = services.GetRequiredService<SavedMarks>();
        InitializeComponent();
        _scroll = new ScrollRestore(() => ContentScroll);
        ViewModel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SavedViewModel.Games)) RenderGames(); }; // a preview's flow arrived
        Loaded += (_, _) =>
        {
            Bindings.Initialize(); // re-hooks x:Bind after StopTracking; no-op otherwise
            _marks.Changed -= OnMarksChanged; // Loaded can repeat without an Unloaded in between
            _marks.Changed += OnMarksChanged;
            if (_ready) _scroll.TryApply(); // else when the lists are there
        };
        Unloaded += (_, _) =>
        {
            Bindings.StopTracking();
            _marks.Changed -= OnMarksChanged;
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _scroll.Request(0); // the page is kept between visits; Back asks for its own place after this
        Load();
    }

    public object? SaveState() => _scroll.Offset;

    public void RestoreState(object state)
    {
        if (state is double offset) _scroll.Request(offset);
    }

    private void Load() => Refresh(ViewModel.LoadAsync, "Couldn't load what you saved");

    /// <summary>Draws the lists after a load or a change, unless a newer one took over, which draws them itself.</summary>
    private async void Refresh(Func<Task<bool>> load, string failed)
    {
        try
        {
            if (!await load()) return;
        }
        catch (Exception ex) { ShowError(failed, ex); }
        Render();
        _ready = true;
        ContentScroll.Opacity = 1;
        if (IsLoaded) _scroll.TryApply();
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void Render()
    {
        Show(TeamsList, TeamsHint, TeamsCount, ViewModel.Teams.Select(t => new TeamCardItem(t, ViewModel.Season)).ToList());
        Show(PlayersList, PlayersHint, PlayersCount, ViewModel.Players.Select(p => RosterItem.From(p, Core.Seasons.Current(DateOnly.FromDateTime(DateTime.Now)))).ToList());
        Show(PerformancesList, PerformancesHint, PerformancesCount, ViewModel.Performances.ToList());
        RenderGames();
        Show(ComparisonsList, ComparisonsHint, ComparisonsCount, ViewModel.Items.ToList());
    }

    private static void Show<T>(ItemsRepeater list, TextBlock hint, TextBlock count, List<T> items)
    {
        // Only what changed is rebuilt: the other sections keep their cards, focus and images.
        if (list.ItemsSource is not List<T> shown || !shown.SequenceEqual(items)) list.ItemsSource = items;
        list.Visibility = Visible(items.Count > 0);
        hint.Visibility = Visible(items.Count == 0);
        count.Text = items.Count > 0 ? items.Count.ToString(CultureInfo.CurrentCulture) : "";
    }

    private void RenderGames()
    {
        var games = ViewModel.Games;
        if (GamesList.ItemsSource is List<GameListItem> shown && shown.Select(g => g.GameId).SequenceEqual(games.Select(g => g.GameId)))
        {
            // The same games: update the cards in place, so an open preview stays open while its flow arrives.
            for (var i = 0; i < games.Count; i++)
            {
                if (ReferenceEquals(shown[i], games[i])) continue;
                shown[i] = games[i];
                if (GamesList.TryGetElement(i) is Grid { Children: [GameCard card, ..] }) card.Game = games[i];
            }
            return;
        }
        Show(GamesList, GamesHint, GamesCount, games.ToList());
    }

    // ---- Removing, with Undo ----

    /// <summary>A bookmark on this page was pressed: its card goes, and can be brought back.</summary>
    private void OnMarksChanged(object? sender, EventArgs e)
    {
        foreach (var g in ViewModel.Games)
            if (!_marks.IsSaved(g.GameId)) OfferUndo("Game removed", () => _marks.Set(g.GameId, 0, true));
        foreach (var p in ViewModel.Performances)
            if (!_marks.IsSaved(p.GameId, p.PlayerId)) OfferUndo($"{p.Name}'s performance removed", () => _marks.Set(p.GameId, p.PlayerId, true));
        // Not while the pressed button is still handling its click: its card is about to go.
        DispatcherQueue.TryEnqueue(Load);
    }

    private void Star_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not TeamCard { Item.Team: { TeamId: var id } team }) return;
        SetFavourite(id, false);
        OfferUndo($"{team.Name} removed from favourites", () => SetFavourite(id, true));
    }

    private void SetFavourite(int teamId, bool favourite) => Refresh(() => ViewModel.SetFavourite(teamId, favourite), "Couldn't change favourites");

    private void PlayerStar_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RosterCard { Player: { } player }) return;
        SetFavouritePlayer(player.PlayerId, false);
        OfferUndo($"{player.Name} removed from favourites", () => SetFavouritePlayer(player.PlayerId, true));
    }

    private void SetFavouritePlayer(int playerId, bool favourite) => Refresh(() => ViewModel.SetFavouritePlayer(playerId, favourite), "Couldn't change favourites");

    private void OfferUndo(string title, Action undo)
    {
        _undo = undo;
        UndoBar.Title = title;
        UndoBar.IsOpen = true;
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        UndoBar.IsOpen = false;
        var undo = _undo;
        _undo = null;
        try { undo?.Invoke(); }
        catch (Exception ex) { ShowError("Couldn't bring it back", ex); }
    }

    // ---- Opening ----

    private void Team_Click(object sender, RoutedEventArgs e)
    {
        if (sender is TeamCard { Item.Team.TeamId: var id }) _navigator.Go("Team", new TeamRef(id, ViewModel.Season.Length > 0 ? ViewModel.Season : null));
    }

    private void Player_Open(object sender, RoutedEventArgs e)
    {
        if (sender is RosterCard { Player.PlayerId: var id }) _navigator.Go("Player", id);
    }

    private void Game_Click(object sender, RoutedEventArgs e)
    {
        if (sender is GameCard { Game: { } game }) _navigator.Go("Game", game.GameId);
    }

    private void Game_FlowWanted(object? sender, FlowWantedEventArgs e) => e.Result = ViewModel.RequestFlow(e.GameId);

    private void Comparison_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ComparisonCard { Item: { Id: var id } item }) return;
        try
        {
            SavedComparison? saved;
            using (var db = _openDb()) saved = db.GetSavedComparisons().FirstOrDefault(s => s.Id == id);
            if (saved == null) { Load(); return; } // deleted elsewhere: refresh
            _compare.Load(saved);
        }
        catch (Exception ex)
        {
            ShowError($"Couldn't open \u201c{item.Name}\u201d", ex);
            return;
        }
        _navigator.Go("Compare");
    }

    /// <summary>Deleting can't be undone, so it asks first in a flyout on the button.</summary>
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ComparisonCard { Item.Id: var id } card) return;
        var flyout = new Flyout();
        var delete = new Button { Content = "Delete", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var cancel = new Button { Content = "Cancel" };
        delete.Click += (_, _) =>
        {
            flyout.Hide();
            Refresh(() => ViewModel.Delete(id), "Couldn't delete the comparison");
        };
        cancel.Click += (_, _) => flyout.Hide();
        flyout.Content = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Delete this comparison?", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { delete, cancel } },
            },
        };
        flyout.ShowAt(card.DeleteTarget);
    }

    private void ShowError(string title, Exception ex)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
