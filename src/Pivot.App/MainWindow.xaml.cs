using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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

        navigator.HistoryChanged += (_, _) => UpdateHistoryButtons();
        navigator.Attach(ContentFrame, Nav);
        navigator.Go("Home");

        // "Last updated" wording depends on the clock ("yesterday" after midnight): re-read it every minute.
        _lastUpdatedTimer = DispatcherQueue.CreateTimer();
        _lastUpdatedTimer.Interval = TimeSpan.FromMinutes(1);
        _lastUpdatedTimer.Tick += (_, _) => ViewModel.RefreshLastUpdatedText();
        _lastUpdatedTimer.Start();
        Closed += (_, _) => _lastUpdatedTimer.Stop();
    }

    public bool HasText(string? s) => !string.IsNullOrEmpty(s);

    /// <summary>The ring-and-status line shows while syncing or once there is something to say.</summary>
    public Visibility ShowStatus(bool isSyncing, string? status) =>
        isSyncing || !string.IsNullOrEmpty(status) ? Visibility.Visible : Visibility.Collapsed;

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

    private int _searchVersion;
    private string? _shownFor; // the text the suggestion list was built for

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var version = ++_searchVersion; // any older search still running is now stale
        var text = sender.Text;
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

    // No TextMemberPath (reflection binding, unsafe when trimmed), and UpdateTextOnSelect is off: the typed text stays.
    private void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
    }

    // Clicking a suggestion, or Enter on a highlighted one, arrives with ChosenSuggestion set; a header or "No results"
    // does nothing. Enter on plain text opens the first row that can be chosen.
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
        _searchVersion++; // a search still running must not reopen the list
        sender.Text = "";
        sender.ItemsSource = null;
        row.Open(_navigator);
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
