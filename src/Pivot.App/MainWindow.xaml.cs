using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Pivot.Core.Data;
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

    public static string Years(int fromYear, int toYear) => $"{fromYear}–{toYear + 1}";

    // ---- Player search ----

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        sender.Description = null; // typing clears the last "No player found"
        sender.ItemsSource = Search(sender.Text);
    }

    // No TextMemberPath (reflection binding, unsafe when trimmed): show the highlighted player's name ourselves.
    private void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is Player player) sender.Text = player.Name;
    }

    // Clicking a suggestion, or Enter on a highlighted one, arrives here with ChosenSuggestion set.
    // SuggestionChosen only sets the text: it also fires while arrowing through the list.
    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var player = args.ChosenSuggestion as Player ?? Search(args.QueryText).FirstOrDefault();
        if (player == null)
        {
            sender.Description = string.IsNullOrWhiteSpace(args.QueryText) ? null : "No player found";
            return;
        }
        sender.Description = null;
        sender.Text = "";
        sender.ItemsSource = null;
        _navigator.Go("Player", player.PlayerId);
    }

    private IReadOnlyList<Player> Search(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        try
        {
            using var db = _openDb();
            return db.SearchPlayers(text, 8);
        }
        catch (Exception)
        {
            return []; // a database problem shows up in the sync status; the box just finds nothing
        }
    }
}
