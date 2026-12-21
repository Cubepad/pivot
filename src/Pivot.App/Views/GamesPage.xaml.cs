using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.Core.Games;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>
/// A game in the day's list, formatted for display. Scores are blank until the game has one; Status then says "Live",
/// "Final" or the tip-off time, and the accessible name ("BOS at LAL, 7:30 PM") carries it.
/// </summary>
public sealed record GameRowItem(string GameId, string AwayAbbr, string AwayScore, string HomeAbbr, string HomeScore,
    string Status, IReadOnlyList<SparkPoint>? Sparkline, int AwayTeamId, int HomeTeamId, string Season, string AutomationName)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

public sealed partial class GamesPage : Page, IPageState
{
    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private bool _syncingDate;
    private readonly ScrollRestore _scroll;

    public GamesViewModel ViewModel { get; }

    public GamesPage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so this subscription dies with it.
        ViewModel = services.GetRequiredService<GamesViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        _scroll = new ScrollRestore(() => GamesScroll);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The shell outlives this page: listen for finished syncs only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
            _scroll.TryApply();
        };
        Unloaded += (_, _) => _shell.SyncCompleted -= OnSyncCompleted;

        RenderDate();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // The first database read happens here, not in the constructor (inside Frame.Navigate), so a failure is shown
        // in the page instead of crashing navigation.
        try
        {
            ViewModel.Load();
            if (e.Parameter is DateOnly day) ViewModel.GoTo(day); // from search: that day, which has games
        }
        catch (Exception ex) { ShowError("Couldn't load the games", ex); }
        RenderDate();
        RenderGames();
    }

    /// <summary>The day shown.</summary>
    private sealed record State(DateOnly Date, double Scroll);

    public object? SaveState() => new State(ViewModel.Date, _scroll.Offset);

    /// <summary>Called after OnNavigatedTo has listed the default day. Any day can be shown, with or without games.</summary>
    public void RestoreState(object state)
    {
        if (state is not State s) return;
        _scroll.Request(s.Scroll); // applied on Loaded, or by the render below once the list has a layout
        if (s.Date == ViewModel.Date) return;
        try { ViewModel.GoTo(s.Date); } // re-renders the date and games through PropertyChanged
        catch (Exception ex) { ShowError("Couldn't show that day", ex); }
    }

    /// <summary>Raised on the UI thread (ShellViewModel dispatches it), so the view model can be touched directly.</summary>
    private void OnSyncCompleted(object? sender, EventArgs e)
    {
        try { ViewModel.Refresh(); }
        catch (Exception ex) { ShowError("Couldn't refresh the games", ex); }
    }

    // ---- View model → UI ----

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GamesViewModel.Date):
                RenderDate();
                GamesScroll.ChangeView(null, 0, null, disableAnimation: true); // a new day starts at the top
                break;
            case nameof(GamesViewModel.Games):
            case nameof(GamesViewModel.Message):
                RenderGames();
                break;
        }
    }

    private void RenderDate()
    {
        _syncingDate = true;
        try { DatePicker.Date = new DateTimeOffset(ViewModel.Date.ToDateTime(TimeOnly.MinValue)); }
        finally { _syncingDate = false; }
    }

    /// <summary>The list the grid shows; replaced only when the day's games change, otherwise updated in place.</summary>
    private List<GameListItem> _shown = [];

    private void RenderGames()
    {
        var items = ViewModel.Games.ToList();
        if (SameGames(_shown, items) && GamesList.ItemsSource == _shown)
        {
            // The same games in the same order (a fetched flow, a refreshed score): update each changed card in place,
            // so cards keep their hover, pending preview and surface instead of being recreated (and fading in again).
            for (var i = 0; i < items.Count; i++)
            {
                if (Equals(_shown[i], items[i])) continue;
                _shown[i] = items[i];
                if (GamesList.TryGetElement(i) is Controls.GameCard card) card.Game = items[i];
            }
        }
        else
        {
            _shown = items;
            GamesList.ItemsSource = items;
        }
        GamesScroll.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        MessageText.Text = ViewModel.Message ?? "";
        MessageText.Visibility = items.Count == 0 && !string.IsNullOrEmpty(ViewModel.Message) ? Visibility.Visible : Visibility.Collapsed;
        _scroll.TryApply();
    }

    public static GameRowItem Item(GameListItem g)
    {
        var away = g.AwayPts?.ToString(CultureInfo.InvariantCulture) ?? "";
        var home = g.HomePts?.ToString(CultureInfo.InvariantCulture) ?? "";
        var score = g.AwayPts != null && g.HomePts != null ? $"{g.AwayAbbr} {away}, {g.HomeAbbr} {home}" : $"{g.AwayAbbr} at {g.HomeAbbr}";
        return new GameRowItem(g.GameId, g.AwayAbbr, away, g.HomeAbbr, home, g.Status, g.Sparkline,
            g.AwayTeamId, g.HomeTeamId, g.Season, $"{score}, {g.Status}");
    }

    // ---- UI → view model ----

    private void DatePicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (_syncingDate) return;
        if (args.NewDate is not { } picked)
        {
            RenderDate(); // cleared: put the current day back
            return;
        }
        _scroll.Cancel();
        try { ViewModel.GoTo(DateOnly.FromDateTime(picked.Date)); }
        catch (Exception ex) { ShowError("Couldn't show that day", ex); }
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        _scroll.Cancel();
        try { ViewModel.Previous(); }
        catch (Exception ex) { ShowError("Couldn't show the previous day", ex); }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        _scroll.Cancel();
        try { ViewModel.Next(); }
        catch (Exception ex) { ShowError("Couldn't show the next day", ex); }
    }

    private void GameCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Controls.GameCard { Game: { } game }) _navigator.Go("Game", game.GameId);
    }

    private static bool SameGames(List<GameListItem> a, List<GameListItem> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
            if (a[i].GameId != b[i].GameId) return false;
        return true;
    }

    /// <summary>The preview wants a flow: fetch it. The updated item reaches the card through RenderGames.</summary>
    private void GameCard_FlowWanted(object? sender, string gameId) => _ = ViewModel.RequestFlow(gameId);

    private void ShowError(string title, Exception ex)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
