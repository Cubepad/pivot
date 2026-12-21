using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pivot.App.Controls;
using Pivot.Core.Data;
using Pivot.Core.Search;
using Pivot.Core.ViewModels;

namespace Pivot.App;

public sealed partial class MainWindow : Window
{
    private readonly Navigator _navigator;
    private readonly Func<PivotDb> _openDb;
    private readonly DispatcherQueueTimer _lastUpdatedTimer;

    public ShellViewModel ViewModel { get; }

    public MainWindow(ShellViewModel viewModel, Navigator navigator, Func<PivotDb> openDb)
    {
        ViewModel = viewModel;
        _navigator = navigator;
        _openDb = openDb;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        // Mouse side buttons: handledEventsToo, so a page control that handles the press doesn't swallow them.
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(RootGrid_PointerPressed), true);
        // A click into the empty box that already has focus (the list closed with Escape, say) reopens the recents;
        // the inner TextBox handles the press, hence handledEventsToo.
        SearchBox.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(SearchBox_PointerPressed), true);

        navigator.HistoryChanged += (_, _) => UpdateHistoryButtons();
        navigator.Attach(ContentFrame, Nav);
        navigator.Go("Home");

        // Rail: the selected item fills its icon, hides its label and plays its animation (silently the first time).
        Nav.SelectionChanged += (_, _) => UpdateRail(animate: true);
        UpdateRail(animate: false);

        // Keep the search box centred on the window whenever either header or the window changes width.
        RootGrid.SizeChanged += (_, _) => UpdateSearchShift();
        TitleLeft.SizeChanged += (_, _) => UpdateSearchShift();
        TitleRight.SizeChanged += (_, _) => UpdateSearchShift();
        SearchPanel.Loaded += (_, _) => UpdateSearchShift();

        // "Last updated" wording depends on the clock ("yesterday" after midnight): re-read it every minute.
        _lastUpdatedTimer = DispatcherQueue.CreateTimer();
        _lastUpdatedTimer.Interval = TimeSpan.FromMinutes(1);
        _lastUpdatedTimer.Tick += (_, _) => ViewModel.RefreshLastUpdatedText();
        _lastUpdatedTimer.Start();
        Closed += (_, _) => _lastUpdatedTimer.Stop();
    }

    public bool HasText(string? s) => !string.IsNullOrEmpty(s);

    private void UpdateRail(bool animate)
    {
        foreach (var item in Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>())
        {
            if (item.Content is RailIcon icon) icon.SetSelected(ReferenceEquals(item, Nav.SelectedItem), animate);
        }
    }

    /// <summary>
    /// The title bar centres its content in the gap between its headers, which is off-centre whenever the headers differ in
    /// width. The search panel is centred on that gap, so its parent's centre is the gap's centre; the shift is how far the
    /// window's centre is from it. The panel's own width never moves the gap, so this can't feed back on itself.
    /// </summary>
    private void UpdateSearchShift()
    {
        if (RootGrid.ActualWidth <= 0 || VisualTreeHelper.GetParent(SearchPanel) is not FrameworkElement gap || gap.ActualWidth <= 0) return;
        var gapCentre = gap.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(gap.ActualWidth / 2, 0)).X;
        var shift = RootGrid.ActualWidth / 2 - gapCentre;
        if (Math.Abs(shift - SearchPanel.Shift) > 0.5) SearchPanel.Shift = shift;
    }

    /// <summary>The one status line in the title bar: "Syncing…" during a run, otherwise when data was last updated.</summary>
    public string StatusLine(bool isSyncing, string lastUpdated) => isSyncing ? "Syncing…" : lastUpdated;

    /// <summary>The status line's tooltip: the full sync status ("Syncing 2025-26 · 3 of 10", "Up to date") and the last update.</summary>
    public string StatusDetail(bool isSyncing, string? syncStatus, string lastUpdated) =>
        isSyncing ? (syncStatus is { } s && s.StartsWith("Syncing", StringComparison.Ordinal) ? s : "Syncing…")
        : string.IsNullOrEmpty(syncStatus) || syncStatus == lastUpdated ? lastUpdated
        : $"{syncStatus} · {lastUpdated}";

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => _ = ViewModel.StartSyncAsync();

    /// <summary>Shows an unexpected error that the app survived. Safe to call before or during layout.</summary>
    public void ShowAppError(string message)
    {
        AppErrorBar.Message = message;
        AppErrorBar.IsOpen = true;
    }

    // ---- Back and forward ----

    private void UpdateHistoryButtons()
    {
        BackButton.IsEnabled = _navigator.CanGoBack;
        ForwardButton.IsEnabled = _navigator.CanGoForward;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) => _navigator.GoBack();

    private void ForwardButton_Click(object sender, RoutedEventArgs e) => _navigator.GoForward();

    private void BackAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _navigator.GoBack();
    }

    private void ForwardAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _navigator.GoForward();
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var properties = e.GetCurrentPoint(RootGrid).Properties;
        if (properties.IsXButton1Pressed)
        {
            e.Handled = true;
            _navigator.GoBack();
        }
        else if (properties.IsXButton2Pressed)
        {
            e.Handled = true;
            _navigator.GoForward();
        }
    }

    // ---- Search ----

    private int _searchVersion; // bumped by every new list request; only the newest one may fill the list
    private string? _shownFor; // the text the suggestion list was built for (null while it shows recents)
    private Task _recentWrite = Task.CompletedTask; // RecentSearches.Add is read-modify-write: one at a time, in order

    // Tabbing or clicking into the empty box shows the recent searches. Focus the app gives the box by itself (at start-up,
    // or coming back to the window) is Programmatic and opens nothing.
    private void SearchBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is Control { FocusState: FocusState.Programmatic }) return;
        if (SearchBox.Text.Length == 0) ShowRecents();
    }

    private void SearchBox_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (SearchBox.Text.Length == 0 && !SearchBox.IsSuggestionListOpen && IsSearchFocused()) ShowRecents();
    }

    /// <summary>Whether keyboard focus is in the search box (on its inner text box).</summary>
    private bool IsSearchFocused()
    {
        if (SearchBox.XamlRoot is not { } root) return false;
        for (var e = FocusManager.GetFocusedElement(root) as DependencyObject; e != null; e = VisualTreeHelper.GetParent(e))
            if (ReferenceEquals(e, SearchBox)) return true;
        return false;
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var text = sender.Text;
        if (text.Length == 0)
        {
            ShowRecents(); // cleared back to empty while typing: the recents come back
            return;
        }
        var version = ++_searchVersion; // any older search or recents load still running is now stale
        if (text.Trim().Length < 2)
        {
            sender.ItemsSource = null;
            return;
        }
        var queue = DispatcherQueue; // read here on the UI thread; the continuation below runs on the pool
        _ = Task.Run(() => RunSearch(text)).ContinueWith(t =>
        {
            // Hop back to the UI thread; only the newest text's result is shown.
            queue.TryEnqueue(() =>
            {
                if (version != _searchVersion) return;
                sender.ItemsSource = t.IsCompletedSuccessfully ? t.Result : null;
                _shownFor = text;
            });
        });
    }

    /// <summary>
    /// Loads the recent searches off the UI thread, after any save still in flight, and shows them under a "Recent"
    /// header. Typing after this bumps the version, so a late load never replaces live results. No recents, no list.
    /// </summary>
    private void ShowRecents()
    {
        var version = ++_searchVersion;
        var queue = DispatcherQueue;
        _ = _recentWrite.ContinueWith(_ => LoadRecents(), TaskScheduler.Default).ContinueWith(t =>
        {
            queue.TryEnqueue(() =>
            {
                // Stale, typed over, or focus has left the box while the load ran: show nothing.
                if (version != _searchVersion || SearchBox.Text.Length != 0 || !IsSearchFocused()) return;
                var recents = t.IsCompletedSuccessfully ? t.Result : Array.Empty<RecentSearch>();
                _shownFor = null;
                if (recents.Count == 0)
                {
                    SearchBox.ItemsSource = null;
                    SearchBox.IsSuggestionListOpen = false;
                    return;
                }
                var rows = new List<SearchRow> { new SearchHeaderRow("Recent") };
                rows.AddRange(recents.Select(r => new SearchRecentRow(r)));
                SearchBox.ItemsSource = rows;
                SearchBox.IsSuggestionListOpen = true;
            });
        }, TaskScheduler.Default);
    }

    // No TextMemberPath (reflection binding, unsafe when trimmed), and UpdateTextOnSelect is off: the typed text stays.
    private void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
    }

    // Clicking a suggestion, or Enter on a highlighted one, arrives with ChosenSuggestion set; a header or "No results"
    // does nothing. Enter on plain text opens the first row that can be chosen. Whatever opens joins the recents.
    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        SearchRow? row;
        if (args.ChosenSuggestion is SearchRow chosen) row = chosen.Selectable ? chosen : null;
        else if (args.QueryText.Trim().Length < 2) row = null;
        else
        {
            // The list on screen only counts when it was built for the text being submitted.
            var shown = _shownFor == args.QueryText ? (sender.ItemsSource as IEnumerable<SearchRow>)?.FirstOrDefault(r => r.Selectable) : null;
            row = shown ?? RunSearch(args.QueryText).FirstOrDefault(r => r.Selectable);
        }
        if (row == null) return;
        _searchVersion++; // a search or recents load still running must not reopen the list
        sender.Text = "";
        sender.ItemsSource = null;
        _shownFor = null;
        if (row.ToRecent() is { } recent) SaveRecent(recent);
        row.Open(_navigator);
    }

    /// <summary>Queues the save behind the previous one, on the pool with its own connection.</summary>
    private void SaveRecent(RecentSearch recent)
    {
        _recentWrite = _recentWrite.ContinueWith(_ =>
        {
            try
            {
                using var db = _openDb();
                RecentSearches.Add(db, recent);
            }
            catch (Exception)
            {
                // Not remembering a search is harmless; a database problem shows up in the sync status.
            }
        }, TaskScheduler.Default);
    }

    private IReadOnlyList<RecentSearch> LoadRecents()
    {
        try
        {
            using var db = _openDb();
            return RecentSearches.Load(db);
        }
        catch (Exception)
        {
            return Array.Empty<RecentSearch>();
        }
    }

    /// <summary>Runs on a background thread (or on Enter, for a text no list has shown yet), with its own connection.</summary>
    private List<SearchRow> RunSearch(string text)
    {
        try
        {
            using var db = _openDb();
            return SearchRow.From(SearchService.Search(db, text, DateOnly.FromDateTime(DateTime.Now)));
        }
        catch (Exception)
        {
            return new List<SearchRow>(); // a database problem shows up in the sync status; the box just finds nothing
        }
    }
}
