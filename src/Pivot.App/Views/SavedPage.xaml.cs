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

/// <summary>A saved performance card; <see cref="Accent"/> is the player's team colour for the current theme.</summary>
public sealed record PerformanceItem(SavedPerformance Performance, Brush Accent)
{
    public string GameId => Performance.GameId;
    public double Score => Performance.Score ?? double.NaN;
    public string Pts => Performance.Pts.ToString(CultureInfo.CurrentCulture);
    public string Reb => Performance.Reb.ToString(CultureInfo.CurrentCulture);
    public string Ast => Performance.Ast.ToString(CultureInfo.CurrentCulture);
    public string GameLine => $"{Performance.TeamAbbr} {Performance.GameText} \u00b7 {Performance.DateText}";
    public string SaveSubject => $"{Performance.Name}'s performance";
    public string AutomationName => Performance + ", open game";
}

/// <summary>Everything the user kept: favourite teams, performances, games and comparisons.</summary>
public sealed partial class SavedPage : Page, IPageState
{
    private readonly Func<PivotDb> _openDb;
    private readonly CompareViewModel _compare;
    private readonly Navigator _navigator;
    private readonly SavedMarks _marks;
    private readonly ScrollRestore _scroll;
    private Action? _undo;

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
        ActualThemeChanged += (_, _) => Render(); // the accent bars are theme-specific
        Loaded += (_, _) =>
        {
            Bindings.Initialize(); // re-hooks x:Bind after StopTracking; no-op otherwise
            _marks.Changed -= OnMarksChanged; // Loaded can repeat without an Unloaded in between
            _marks.Changed += OnMarksChanged;
            _scroll.TryApply();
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
        Load();
    }

    public object? SaveState() => _scroll.Offset;

    public void RestoreState(object state)
    {
        if (state is double offset) _scroll.Request(offset);
    }

    private void Load()
    {
        try { ViewModel.Load(); }
        catch (Exception ex) { ShowError("Couldn't load what you saved", ex); }
        Render();
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void Render()
    {
        Show(TeamsList, TeamsHint, TeamsCount, ViewModel.Teams.Select(t => new TeamTileItem(t.TeamId, t.Name, t.Abbr, t.RecordText,
            TeamBrushes.Visible(t.TeamId, ViewModel.Season, ActualTheme), TeamTileItem.AutomationOf(t.Name, t.RecordText, true), ViewModel.Season, true)).ToList());
        Show(PerformancesList, PerformancesHint, PerformancesCount, ViewModel.Performances
            .Select(p => new PerformanceItem(p, TeamBrushes.Visible(p.TeamId, p.Season, ActualTheme))).ToList());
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
        if (sender is not FrameworkElement { Tag: int id } || ViewModel.Teams.FirstOrDefault(t => t.TeamId == id) is not { } team) return;
        SetFavourite(id, false);
        OfferUndo($"{team.Name} removed from favourites", () => SetFavourite(id, true));
    }

    private void SetFavourite(int teamId, bool favourite)
    {
        try { ViewModel.SetFavourite(teamId, favourite); }
        catch (Exception ex) { ShowError("Couldn't change favourites", ex); }
        Render();
    }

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
        if (sender is FrameworkElement { Tag: int id }) _navigator.Go("Team", new TeamRef(id, ViewModel.Season.Length > 0 ? ViewModel.Season : null));
    }

    private void Game_Click(object sender, RoutedEventArgs e)
    {
        if (sender is GameCard { Game: { } game }) _navigator.Go("Game", game.GameId);
    }

    private void Game_FlowWanted(object? sender, FlowWantedEventArgs e) => e.Result = ViewModel.RequestFlow(e.GameId);

    private void Performance_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string gameId }) _navigator.Go("Game", gameId);
    }

    private void Player_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int id }) _navigator.Go("Player", id);
    }

    public static string DetailLabel(string mode, DateTimeOffset createdAt) =>
        $"{mode switch { "HeadToHead" => "Head-to-head", "Career" => "Career", _ => "This season" }} \u00b7 {createdAt.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture)}";

    public static string OpenLabel(string name, string players) => $"{name}, {players}, open in Compare";

    public static string DeleteLabel(string name) => $"Delete {name}";

    private void Comparison_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: long id } || ViewModel.Items.FirstOrDefault(i => i.Id == id) is not { } item) return;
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
        if (sender is not Button { Tag: long id } button) return;
        var flyout = new Flyout();
        var delete = new Button { Content = "Delete", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var cancel = new Button { Content = "Cancel" };
        delete.Click += (_, _) =>
        {
            flyout.Hide();
            try { ViewModel.Delete(id); }
            catch (Exception ex) { ShowError("Couldn't delete the comparison", ex); }
            Render();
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
        flyout.ShowAt(button);
    }

    private void ShowError(string title, Exception ex)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
