using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Pivot.App.Views;
using Pivot.Core.Navigation;

namespace Pivot.App;

/// <summary>A game to open on its Shots tab, with one of the shots pointed out.</summary>
public sealed record GameShot(string GameId, Core.Shots.Shot Shot);

/// <summary>
/// The one way to move between pages. Navigates the Frame and keeps the NavigationView selection in step,
/// without the selection change navigating a second time. Keeps the back/forward history; the Frame's own
/// back stack is cleared after every navigation, so this history is the only one.
/// </summary>
public sealed class Navigator
{
    private readonly NavHistory _history = new();
    private Frame? _frame;
    private NavigationView? _nav;
    private bool _selecting;
    private bool _navigating;
    private object? _lastParameter;

    public bool CanGoBack => _history.CanGoBack;

    public bool CanGoForward => _history.CanGoForward;

    /// <summary>Raised on the UI thread after every navigation: CanGoBack and CanGoForward may have changed.</summary>
    public event EventHandler? HistoryChanged;

    /// <summary>Called once by MainWindow after InitializeComponent.</summary>
    public void Attach(Frame frame, NavigationView nav)
    {
        if (_frame != null) throw new InvalidOperationException("Navigator is already attached.");
        _frame = frame;
        _nav = nav;
        nav.SelectionChanged += OnSelectionChanged;
    }

    /// <summary>
    /// Drops the pages kept between visits (NavigationCacheMode), so each is built anew. For a theme change: a page that isn't
    /// on screen never hears of one, and would come back with the old theme's badges.
    /// </summary>
    public void ForgetPages()
    {
        if (_frame is not { } frame) return;
        var size = frame.CacheSize;
        frame.CacheSize = 0;
        frame.CacheSize = size;
    }

    /// <summary>
    /// Tags: Home, Compare, Teams, Standings, Playoffs, Games (takes an optional DateOnly day), Saved, Settings (a footer item); and, with no nav item, Player (takes an int player id),
    /// Game (takes a string game id, or a GameShot to open on), Team (takes a TeamRef), TeamCompare (takes a TeamPair) and StatSearch (takes the question).
    /// </summary>
    public void Go(string tag, object? parameter = null)
    {
        Navigate(tag, parameter);
        Select(tag);
    }

    public void GoBack() => Travel(back: true);

    public void GoForward() => Travel(back: false);

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_selecting) return;
        if (args.IsSettingsSelected) Navigate("Settings", null);
        else if (args.SelectedItem is NavigationViewItem { Tag: string tag }) Navigate(tag, null);
    }

    /// <summary>A new navigation: adds a history entry, dropping anything forward of the current one.</summary>
    private void Navigate(string tag, object? parameter)
    {
        var frame = _frame ?? throw new InvalidOperationException("Navigator is not attached.");
        var (page, arg) = Resolve(tag, parameter);

        // Second guard against double navigation: already showing exactly this page.
        if (frame.CurrentSourcePageType == page && Equals(_lastParameter, arg)) return;
        SaveCurrentState();
        if (!Show(frame, page, arg, TransitionFor(tag, travel: false))) return;
        _history.Push(tag, parameter);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Moves one entry back or forward and shows it with its saved state. Ignored while a navigation is still inside
    /// Frame.Navigate, so a burst of presses moves one step per finished navigation and the index stays in step.
    /// </summary>
    private void Travel(bool back)
    {
        if (_frame is not { } frame || _navigating) return;
        if (back ? !_history.CanGoBack : !_history.CanGoForward) return;

        SaveCurrentState();
        var entry = back ? _history.Back() : _history.Forward();
        if (entry == null) return;

        var (page, arg) = Resolve(entry.Tag, entry.Parameter);
        var shown = false;
        try { shown = Show(frame, page, arg, TransitionFor(entry.Tag, travel: true)); }
        finally
        {
            // The page didn't change (cancelled or threw): put the index back on the page still showing.
            if (!shown)
            {
                if (back) _history.Forward();
                else _history.Back();
                HistoryChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        if (!shown) return;

        Select(entry.Tag);
        if (entry.State != null && frame.Content is IPageState state) state.RestoreState(entry.State);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private static (Type Page, object? Arg) Resolve(string tag, object? parameter) => tag switch
    {
        "Home" => (typeof(HomePage), parameter),
        "Compare" => (typeof(ComparePage), parameter),
        "Players" => (typeof(PlayersPage), parameter),
        "Saved" => (typeof(SavedPage), parameter),
        "Standings" => (typeof(StandingsPage), parameter),
        "Playoffs" => (typeof(PlayoffsPage), parameter),
        "Games" => (typeof(GamesPage), parameter),
        "Player" => (typeof(PlayerPage), parameter), // the int player id, or a PlayerSeason
        "Game" => (typeof(GamePage), parameter), // the string game id, or a GameShot
        "Team" => (typeof(TeamPage), parameter), // a TeamRef; records compare by value, so the guard works
        "Teams" => (typeof(TeamsPage), parameter),
        "TeamCompare" => (typeof(TeamComparePage), parameter), // a TeamPair, also a record
        "StatSearch" => (typeof(StatSearchPage), parameter), // the question
        "Settings" => (typeof(SettingsPage), parameter),
        _ => (typeof(PlaceholderPage), (object?)tag),
    };

    /// <summary>Keeps the leaving page's choices on its history entry, for Back or Forward to restore.</summary>
    private void SaveCurrentState()
    {
        if (_frame?.Content is IPageState page) _history.SaveState(page.SaveState());
    }

    private static NavigationTransitionInfo TransitionFor(string tag, bool travel) => !Controls.Motion.Enabled ? new SuppressNavigationTransitionInfo() : NavTransitions.For(tag, travel) switch
    {
        NavTransition.Entrance => new EntranceNavigationTransitionInfo(),
        NavTransition.DrillIn => new DrillInNavigationTransitionInfo(),
        _ => new SuppressNavigationTransitionInfo(),
    };

    private bool Show(Frame frame, Type page, object? arg, NavigationTransitionInfo transition)
    {
        _navigating = true;
        try
        {
            var shown = frame.Navigate(page, arg, transition);
            if (shown) _lastParameter = arg;
            frame.BackStack.Clear(); // not in the finally: after a page that failed this throws too, and would hide why
            return shown;
        }
        finally
        {
            _navigating = false;
        }
    }

    private void Select(string tag)
    {
        if (_nav == null) return;
        // Settings is a footer item with its own tag; the built-in settings item is the fallback if it's shown instead.
        var item = _nav.MenuItems.Concat(_nav.FooterMenuItems).OfType<NavigationViewItem>()
                       .FirstOrDefault(i => (string?)i.Tag == tag)
                   ?? (tag == "Settings" && _nav.IsSettingsVisible ? _nav.SettingsItem : null);
        if (ReferenceEquals(_nav.SelectedItem, item)) return;
        _selecting = true;
        try { _nav.SelectedItem = item; } // null for Player, Game, Team, TeamCompare and StatSearch, which have no nav item
        finally { _selecting = false; }
    }
}
