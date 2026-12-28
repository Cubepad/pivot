using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pivot.App.Controls;
using Pivot.App.Views;
using Pivot.Core;
using Pivot.Core.Data;
using Pivot.Core.Live;
using Pivot.Core.Search;
using Pivot.Core.StatSearch;
using Pivot.Core.ViewModels;

namespace Pivot.App;

public sealed partial class MainWindow : Window
{
    private readonly Navigator _navigator;
    private readonly Func<PivotDb> _openDb;
    private readonly AppSettings _settings;
    private readonly DispatcherQueueTimer _lastUpdatedTimer, _liveTimer;
    private readonly WindowMica? _mica;

    public ShellViewModel ViewModel { get; }

    public MainWindow(ShellViewModel viewModel, Navigator navigator, Func<PivotDb> openDb, AppSettings settings, LiveScores live, MiniPlayers minis)
    {
        ViewModel = viewModel;
        _navigator = navigator;
        _openDb = openDb;
        _settings = settings;
        InitializeComponent();

        _mica = WindowMica.For(this);

        // Settings that reach the whole window, now and whenever they change.
        Apply(settings);
        settings.PropertyChanged += (_, e) =>
        {
            Apply(settings);
            if (e.PropertyName == nameof(AppSettings.Colour)) { Accent.Use(settings.Colour); ShowColour(); }
            if (e.PropertyName == nameof(AppSettings.LiveScores)) _ = live.TickAsync(); // show or clear them at once
        };
        viewModel.Follow(live);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall; // 48 px, to match the bar
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        // Mouse side buttons: handledEventsToo, so a page control that handles the press doesn't swallow them.
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(RootGrid_PointerPressed), true);
        // A click into the empty box that already has focus (the list closed with Escape, say) reopens the recents;
        // the inner TextBox handles the press, hence handledEventsToo.
        SearchBox.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(SearchBox_PointerPressed), true);
        SearchBox.LostFocus += (_, _) => _boxPressed = false;

        SearchBox.Loaded += (_, _) => SetUpPopout();
        // The window's first focus lands in the search box, marked as if by keyboard when Pivot was started with one.
        RootGrid.ActualThemeChanged += (_, _) => ShowColour();
        RootGrid.Loaded += async (_, _) =>
        {
            ShowColour(); // only now is the theme known
            await FocusSettles();
        };

        navigator.HistoryChanged += (_, _) =>
        {
            UpdateHistoryButtons();
            FollowPage();
        };
        navigator.Attach(ContentFrame, Nav);
        AddPageShortcuts();
        navigator.Go(settings.StartPage);

        // Rail: the selected item fills its icon, hides its label and plays its animation (silently the first time).
        Nav.SelectionChanged += (_, _) => UpdateRail(animate: true);
        UpdateRail(animate: false);

        // Title bar: size the search box, keep clear of the caption buttons, and tell Windows which parts are clickable
        // whenever anything in it moves; caption button colours follow the theme.
        AppTitleBar.SizeChanged += (_, _) => UpdateTitleBar();
        TitleLeft.SizeChanged += (_, _) => UpdateTitleBar();
        TitleRight.SizeChanged += (_, _) => UpdateTitleBar();
        SearchArea.SizeChanged += (_, _) => UpdateTitleBar();
        AppTitleBar.Loaded += (_, _) =>
        {
            AppTitleBar.XamlRoot.Changed += (_, _) => UpdateTitleBar(); // DPI changes
            UpdateTitleBar();
            UpdateCaptionColors();
        };
        AppTitleBar.ActualThemeChanged += (_, _) =>
        {
            UpdateCaptionColors();
            navigator.ForgetPages();
        };

        // The status depends on the clock ("5 min ago"): re-read it every minute.
        _lastUpdatedTimer = DispatcherQueue.CreateTimer();
        _lastUpdatedTimer.Interval = TimeSpan.FromMinutes(1);
        _lastUpdatedTimer.Tick += (_, _) =>
        {
            ViewModel.RefreshLastUpdatedText();
            _ = ViewModel.SyncIfDue(settings.SyncEveryMinutes);
        };
        _lastUpdatedTimer.Start();

        // Live scores only while the window or a small one is on screen: minimised or hidden, nothing is asked for; back again, at once.
        _liveTimer = DispatcherQueue.CreateTimer();
        _liveTimer.Interval = LiveScores.Interval;
        _liveTimer.Tick += (_, _) => { if (Visible || minis.AnyVisible) _ = live.TickAsync(); };
        _liveTimer.Start();
        VisibilityChanged += (_, e) => { if (e.Visible) _ = live.TickAsync(); };
        _ = live.TickAsync();

        // With a mini player or the score popup open, closing only hides this window: the app then ends with the last of them.
        AppWindow.Closing += (_, e) =>
        {
            if (!minis.AnyOpen) return;
            e.Cancel = true;
            AppWindow.Hide();
        };
        minis.MainIsHidden = () => !AppWindow.IsVisible;
        minis.AllClosed += () => DispatcherQueue.TryEnqueue(() => { if (!_closed && !AppWindow.IsVisible && !minis.AnyOpen) Close(); });
        minis.GameWanted += OpenGame;

        Closed += (_, _) =>
        {
            _closed = true;
            _lastUpdatedTimer.Stop();
            _liveTimer.Stop();
            _mica?.Dispose();
            minis.CloseAll(); // the app ends with its last window
        };
    }

    private bool _closed;

    /// <summary>The focus a window gets when it opens or comes back may land in the search box: that opens nothing.</summary>
    private async Task FocusSettles()
    {
        _started = false;
        await Task.Delay(500);
        _started = true;
    }

    /// <summary>In front, on a game's page.</summary>
    public void OpenGame(string id)
    {
        BringBack();
        _navigator.Go("Game", id);
        // To the page: left in the search box, the focus would open its list over the game.
        if (ContentFrame.Content is not Page page) return;
        if (page.IsLoaded) page.Focus(FocusState.Programmatic);
        else page.Loaded += FocusOnce;

        void FocusOnce(object sender, RoutedEventArgs e)
        {
            page.Loaded -= FocusOnce;
            page.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>In front again, from hidden, minimised or behind other windows.</summary>
    public void BringBack()
    {
        if (_closed) return;
        _ = FocusSettles();
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)); // Activate alone may only flash the taskbar button
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    internal static ElementTheme ThemeOf(AppSettings settings) => settings.Theme switch
    {
        "Light" => ElementTheme.Light,
        "Dark" => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    private void Apply(AppSettings settings)
    {
        RootGrid.RequestedTheme = ThemeOf(settings);
        Motion.Allowed = settings.Animations;
        CardPreview.Allowed = settings.GamePreviews;
        TeamSurfaceLayer.Allowed = settings.TeamColours; // read as each page is built
    }

    /// <summary>Puts the picked colour on every brush, which all windows share, and on this window's Mica.</summary>
    private void ShowColour()
    {
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        Accent.Repaint(_settings.Colour, dark, SearchBox.Resources);
        _mica?.Show(dark);
    }

    public bool HasText(string? s) => !string.IsNullOrEmpty(s);

    private void UpdateRail(bool animate)
    {
        foreach (var item in Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>())
        {
            if (item.Content is RailIcon icon) icon.SetSelected(ReferenceEquals(item, Nav.SelectedItem), animate);
        }
        _ = FixStripsAsync();
    }

    /// <summary>
    /// Going to a page without a rail item (a player, a search answer) clears the selection, but NavigationView can leave
    /// its blue strip beside the last item, notably the first time a footer item was used. Hides it then, and shows
    /// it again when an item is next selected; once at once, and once after NavigationView's own animation.
    /// </summary>
    private async Task FixStripsAsync()
    {
        await Task.Delay(50);
        FixStrips();
        await Task.Delay(700);
        FixStrips();

        void FixStrips()
        {
            foreach (var item in Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>())
            {
                if (Strip(item) is not { } strip) continue;
                if (ReferenceEquals(item, Nav.SelectedItem)) strip.Opacity = 1;
                else if (Nav.SelectedItem is null) strip.Opacity = 0; // otherwise it may still be sliding to the new item
            }
        }

        static UIElement? Strip(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement { Name: "SelectionIndicator" } found) return found;
                if (Strip(child) is { } deeper) return deeper;
            }
            return null;
        }
    }

    /// <summary>Below this the box can no longer stay centred between equal sides, and takes the space between them instead.</summary>
    private const double MinCentredBoxWidth = 280;

    /// <summary>A window narrower than this drops the app's name and the status from the title bar.</summary>
    private const double TightWidth = 820;

    /// <summary>The box with its advanced search switch: a whole question fits.</summary>
    private const double MaxBoxWidth = 760;

    /// <summary>
    /// Lays out the title bar and registers its clickable parts. With room, the box sits in an Auto column between two
    /// equal star columns, so it is centred on the window, as wide as fits beside the wider side. In a
    /// narrow window the sides go Auto and the box takes what is left. Everything but the buttons, the box and the status
    /// stays draggable. Safe to call repeatedly: it only sets values that changed.
    /// </summary>
    private const double MinWindowWidth = 600, MinWindowHeight = 480;

    private void UpdateTitleBar()
    {
        var root = AppTitleBar.XamlRoot;
        var width = AppTitleBar.ActualWidth;
        if (root is null || width <= 0) return;
        var scale = root.RasterizationScale;

        // Any smaller and the pages' tables no longer fit.
        if (AppWindow.Presenter is OverlappedPresenter overlapped && overlapped.PreferredMinimumWidth != (int)(MinWindowWidth * scale))
            (overlapped.PreferredMinimumWidth, overlapped.PreferredMinimumHeight) = ((int)(MinWindowWidth * scale), (int)(MinWindowHeight * scale));

        // Keep clear of the minimise, maximise and close buttons.
        var inset = AppWindow.TitleBar.RightInset / scale;
        var rightMargin = new Thickness(8, 0, inset + 8, 0);
        if (TitleRight.Margin != rightMargin) TitleRight.Margin = rightMargin;

        // In a narrow window the search box needs the room more than the app's name and the status do.
        AppNameText.Visibility = StatusArea.Visibility = width < TightWidth ? Visibility.Collapsed : Visibility.Visible;

        const double gap = 16;
        var left = TitleLeft.ActualWidth + TitleLeft.Margin.Left + TitleLeft.Margin.Right;
        var right = TitleRight.ActualWidth + rightMargin.Left + rightMargin.Right;
        var centred = width - 2 * Math.Max(left, right) - 2 * gap;
        if (centred >= MinCentredBoxWidth)
        {
            SetColumns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
            var box = Math.Min(MaxBoxWidth, centred);
            if (Math.Abs(SearchArea.Width - box) > 0.5 || double.IsNaN(SearchArea.Width)) SearchArea.Width = box;
            SearchArea.Margin = new Thickness(0);
        }
        else
        {
            SetColumns(GridLength.Auto, new GridLength(1, GridUnitType.Star));
            if (!double.IsNaN(SearchArea.Width)) SearchArea.Width = double.NaN;
            SearchArea.Margin = new Thickness(gap, 0, gap, 0);
        }

        // Without room for its word, the advanced search switch shows only its icon.
        AdvancedLabel.Visibility = SearchArea.ActualWidth is > 0 and < 380 ? Visibility.Collapsed : Visibility.Visible;

        ShowPrompt();

        // Clickable parts; the rest of the bar (logo, name, empty space) drags the window and double-click maximises.
        var parts = new FrameworkElement[] { BackButton, ForwardButton, SearchArea, TitleRight };
        var rects = parts
            .Where(e => e.ActualWidth > 0 && e.Visibility == Visibility.Visible)
            .Select(e =>
            {
                var r = e.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
                return new Windows.Graphics.RectInt32(
                    (int)Math.Round(r.X * scale), (int)Math.Round(r.Y * scale),
                    (int)Math.Round(r.Width * scale), (int)Math.Round(r.Height * scale));
            })
            .ToArray();
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, rects);
    }

    private void SetColumns(GridLength sides, GridLength box)
    {
        if (!TitleLeftColumn.Width.Equals(sides)) TitleLeftColumn.Width = sides;
        if (!TitleRightColumn.Width.Equals(sides)) TitleRightColumn.Width = sides;
        if (!TitleBoxColumn.Width.Equals(box)) TitleBoxColumn.Width = box;
    }

    /// <summary>The caption buttons sit on our own bar, so their colours follow the app's theme by hand.</summary>
    private void UpdateCaptionColors() => ColorCaption(AppWindow.TitleBar, AppTitleBar.ActualTheme == ElementTheme.Dark);

    internal static void ColorCaption(AppWindowTitleBar bar, bool dark)
    {
        var fore = dark ? Colors.White : Colors.Black;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = fore;
        bar.ButtonHoverForegroundColor = fore;
        bar.ButtonPressedForegroundColor = fore;
        bar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x0F, 0, 0, 0);
        bar.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x0A, 0, 0, 0);
        bar.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(0x5D, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x5C, 0, 0, 0);
    }

    public Visibility ShowUnless(bool hidden) => hidden ? Visibility.Collapsed : Visibility.Visible;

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

    private void RefreshAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _ = ViewModel.StartSyncAsync();
    }

    private void SearchAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Keyboard);
        if (SearchBox.Text.Length == 0) ShowRecents();
    }

    /// <summary>Ctrl+1 to Ctrl+8 for the rail's pages from top to bottom, also on the number pad, and Ctrl+comma for Settings as in other apps.</summary>
    private void AddPageShortcuts()
    {
        var number = 1;
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag is not string tag) continue;
            Add(Windows.System.VirtualKey.Number0 + number, tag);
            Add(Windows.System.VirtualKey.NumberPad0 + number, tag);
            ToolTipService.SetToolTip(item, $"{tag} (Ctrl+{number++})");
        }
        // The search box, when it has the focus, keeps Ctrl+comma from an accelerator: it is caught on its way there.
        RootGrid.PreviewKeyDown += (_, e) =>
        {
            const Windows.System.VirtualKey comma = (Windows.System.VirtualKey)188;
            if (e.Key != comma || !IsDown(Windows.System.VirtualKey.Control) || IsDown(Windows.System.VirtualKey.Menu) || IsDown(Windows.System.VirtualKey.Shift)) return;
            e.Handled = true;
            _navigator.Go("Settings");
        };
        if (Nav.FooterMenuItems.OfType<NavigationViewItem>().FirstOrDefault() is { } settings) ToolTipService.SetToolTip(settings, "Settings (Ctrl+,)");

        void Add(Windows.System.VirtualKey key, string tag)
        {
            var shortcut = new KeyboardAccelerator { Modifiers = Windows.System.VirtualKeyModifiers.Control, Key = key };
            shortcut.Invoked += (_, e) =>
            {
                e.Handled = true;
                _navigator.Go(tag);
            };
            RootGrid.KeyboardAccelerators.Add(shortcut);
        }
    }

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
        if (!IsInSearch(e.OriginalSource as DependencyObject)) _boxPressed = false;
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
    private bool _started; // the window has had its first focus since it opened or came back
    private bool _boxPressed; // the last press was on the search box
    private string? _shownFor; // the text the suggestion list was built for (null while it shows recents)
    private Task _recentWrite = Task.CompletedTask; // RecentSearches.Add is read-modify-write: one at a time, in order

    // ---- Advanced search: a question about stats, answered on its own page ----

    private const string SearchPrompt = "Search players, teams and games";
    private const string AdvancedPrompt = "Try \u201cover 40 points this month\u201d";
    private bool _onAnswer; // the advanced search page is showing

    private bool Advanced => AdvancedToggle.IsChecked == true;

    /// <summary>What the empty box says, in fewer words where the whole of it would be cut off.</summary>
    private void ShowPrompt()
    {
        var narrow = SearchBox.ActualWidth is > 0 and < 270;
        var prompt = Advanced ? narrow ? "Ask about stats" : AdvancedPrompt : narrow ? "Search" : SearchPrompt;
        if (SearchBox.PlaceholderText != prompt) SearchBox.PlaceholderText = prompt;
    }

    private void AdvancedToggle_Changed(object sender, RoutedEventArgs e)
    {
        var on = Advanced;
        ShowAiLook(on);
        ShowPrompt();
        var name = on ? "Advanced search, ask about stats in your own words" : SearchPrompt;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SearchBox, name);
        if (InnerTextBox(SearchBox) is { } inner) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(inner, name); // it copied the first name
        _searchVersion++; // the other mode's list must not open now
        _shownFor = null;
        SearchBox.ItemsSource = null;
        SearchBox.IsSuggestionListOpen = false;
        if (on) ((App)Application.Current).Services.GetRequiredService<ILocalModel>().Prepare();
        if (_following) return;
        if (!on) SearchBox.Text = "";
        SearchBox.Focus(FocusState.Programmatic);
        if (on && SearchBox.Text.Length == 0) ShowRecents(); // the examples
    }

    private Thickness? _boxPadding;

    /// <summary>The look of Windows' own AI search while questions can be asked, and the ordinary box otherwise.</summary>
    private void ShowAiLook(bool on)
    {
        AiBoxLook.Visibility = AiToggleLook.Visibility = AdvancedAiIcon.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        AdvancedIcon.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        SearchBox.QueryIcon = on ? new FontIcon { Glyph = "\uE72A", FontSize = 12 } : new SymbolIcon(Symbol.Find); // the AI magnifier is on the left
        if (InnerTextBox(SearchBox) is not { } inner) return;
        var usual = _boxPadding ??= inner.Padding;
        inner.Padding = on ? new Thickness(36, usual.Top, usual.Right, usual.Bottom) : usual;
    }

    /// <summary>
    /// Makes the suggestion list open like the Store's: it unrolls from under the box, over a strong blur of the page. The
    /// blur only reaches what is in the same window, hence keeping the list inside it.
    /// </summary>
    private void SetUpPopout()
    {
        if (Find<Microsoft.UI.Xaml.Controls.Primitives.Popup>(SearchBox) is not { Child: FrameworkElement list } popup) return;
        popup.ShouldConstrainToRootBounds = true;
        var corners = AiBoxLook.CornerRadius;
        // Opened comes a frame or more after the list is on screen; the property changes before anything is drawn.
        popup.RegisterPropertyChangedCallback(Microsoft.UI.Xaml.Controls.Primitives.Popup.IsOpenProperty, (_, _) =>
        {
            // The box squares its corners where the list joins it.
            AiBoxLook.CornerRadius = popup.IsOpen ? new CornerRadius(corners.TopLeft, corners.TopRight, 0, 0) : corners;
            if (popup.IsOpen) Motion.HideUntilUnrolled(list);
        });
        popup.Opened += (_, _) => Motion.Unroll(list);
    }

    private static TextBox? InnerTextBox(DependencyObject root) => Find<TextBox>(root);

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as T ?? Find<T>(child)) is { } found) return found;
        }
        return null;
    }

    private bool _following;

    /// <summary>The answer page keeps its question in the box, ready to change; leaving it brings the normal search back.</summary>
    private void FollowPage()
    {
        var question = (ContentFrame.Content as StatSearchPage)?.ViewModel.Question;
        if (question is null && !_onAnswer) return;
        _onAnswer = question is not null;
        _following = true;
        try
        {
            AdvancedToggle.IsChecked = _onAnswer;
            SearchBox.Text = question ?? "";
        }
        finally { _following = false; }
    }

    /// <summary>Escape leaves advanced search, once the suggestion list is closed.</summary>
    private void SearchArea_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape || !Advanced || SearchBox.IsSuggestionListOpen) return;
        e.Handled = true;
        AdvancedToggle.IsChecked = false;
    }

    /// <summary>The advanced search page before anything is asked: the records and milestones.</summary>
    private void OpenRecords()
    {
        _searchVersion++;
        SearchBox.ItemsSource = null;
        SearchBox.IsSuggestionListOpen = false;
        _navigator.Go("StatSearch", "");
    }

    private void Ask(string question)
    {
        question = question.Trim();
        if (question.Length < 2) return;
        _searchVersion++;
        SearchBox.ItemsSource = null;
        SearchBox.IsSuggestionListOpen = false;
        SearchBox.Text = question;
        _navigator.Go("StatSearch", question);
    }

    // Tabbing or clicking into the empty box shows the recent searches. Focus it gets by itself opens nothing: at start-up, coming back
    // to the window, or when the link that was clicked goes away with its page. That one is marked as if by keyboard or pointer too,
    // so what counts is that Tab is down or the box was pressed.
    private void SearchBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (!_started || e.OriginalSource is not Control { FocusState: var how }) return;
        var meant = how == FocusState.Pointer ? _boxPressed : how == FocusState.Keyboard && IsDown(Windows.System.VirtualKey.Tab);
        if (meant && SearchBox.Text.Length == 0) ShowRecents();
    }

    private static bool IsDown(Windows.System.VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void SearchBox_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _boxPressed = true;
        if (SearchBox.Text.Length == 0 && !SearchBox.IsSuggestionListOpen && IsSearchFocused()) ShowRecents();
    }

    /// <summary>Whether keyboard focus is in the search box (on its inner text box).</summary>
    private bool IsSearchFocused() => SearchBox.XamlRoot is { } root && IsInSearch(FocusManager.GetFocusedElement(root) as DependencyObject);

    private bool IsInSearch(DependencyObject? element)
    {
        for (var e = element; e != null; e = VisualTreeHelper.GetParent(e))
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
        if (Advanced)
        {
            sender.ItemsSource = null; // the answer gets its own page
            return;
        }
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
        if (Advanced)
        {
            _shownFor = null;
            var examples = new List<SearchRow> { new SearchExampleRow(StatSearchPage.RecordsTitle, Records: true), new SearchHeaderRow("Try asking") };
            examples.AddRange(StatSearchPage.Examples.Select(x => new SearchExampleRow(x)));
            SearchBox.ItemsSource = examples;
            SearchBox.IsSuggestionListOpen = true;
            return;
        }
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
        if (Advanced)
        {
            if (args.ChosenSuggestion is SearchExampleRow { Records: true }) OpenRecords();
            else if (args.ChosenSuggestion is SearchExampleRow example) Ask(example.Text);
            else if (args.ChosenSuggestion is null) Ask(args.QueryText);
            return;
        }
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
            return SearchRow.From(SearchService.Search(db, text, DateOnly.FromDateTime(DateTime.Now), _settings.Era));
        }
        catch (Exception)
        {
            return new List<SearchRow>(); // a database problem shows up in the sync status; the box just finds nothing
        }
    }
}
