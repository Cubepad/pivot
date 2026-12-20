using Microsoft.UI.Xaml.Controls;
using Pivot.App.Views;

namespace Pivot.App;

/// <summary>
/// The one way to move between pages. Navigates the Frame and keeps the NavigationView selection in step,
/// without the selection change navigating a second time.
/// </summary>
public sealed class Navigator
{
    private Frame? _frame;
    private NavigationView? _nav;
    private bool _selecting;
    private object? _lastParameter;

    /// <summary>Called once by MainWindow after InitializeComponent.</summary>
    public void Attach(Frame frame, NavigationView nav)
    {
        if (_frame != null) throw new InvalidOperationException("Navigator is already attached.");
        _frame = frame;
        _nav = nav;
        nav.SelectionChanged += OnSelectionChanged;
    }

    /// <summary>
/// Tags: Home, Compare, Teams, Standings, Games, Saved; and, with no nav item, Player (takes an int player id),
/// Game (takes a string game id), Team (takes a TeamRef) and TeamCompare (takes a TeamPair).
/// </summary>
    public void Go(string tag, object? parameter = null)
    {
        Navigate(tag, parameter);
        Select(tag);
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_selecting) return;
        if (args.SelectedItem is NavigationViewItem { Tag: string tag }) Navigate(tag, null);
    }

    private void Navigate(string tag, object? parameter)
    {
        if (_frame == null) throw new InvalidOperationException("Navigator is not attached.");
        var (page, arg) = tag switch
        {
            "Compare" => (typeof(ComparePage), parameter),
            "Saved" => (typeof(SavedPage), parameter),
            "Standings" => (typeof(StandingsPage), parameter),
            "Games" => (typeof(GamesPage), parameter),
            "Player" => (typeof(PlayerPage), parameter), // the int player id
            "Game" => (typeof(GamePage), parameter), // the string game id
            "Team" => (typeof(TeamPage), parameter), // a TeamRef; records compare by value, so the guard below works
            // Placeholder until the Team compare page exists: it shows the tag and ignores the TeamPair.
            "TeamCompare" => (typeof(PlaceholderPage), (object?)tag),
            _ => (typeof(PlaceholderPage), (object?)tag),
        };

        // Second guard against double navigation: already showing exactly this page.
        if (_frame.CurrentSourcePageType == page && Equals(_lastParameter, arg)) return;
        _lastParameter = arg;
        _frame.Navigate(page, arg);
    }

    private void Select(string tag)
    {
        if (_nav == null) return;
        var item = _nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string?)i.Tag == tag);
        if (ReferenceEquals(_nav.SelectedItem, item)) return;
        _selecting = true;
        try { _nav.SelectedItem = item; } // null for Player and Game, which have no nav item
        finally { _selecting = false; }
    }
}
