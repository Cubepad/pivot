using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Pivot.Core;
using Pivot.Core.Layout;
using Pivot.Core.Live;
using Pivot.Core.Shots;
using Pivot.Core.ViewModels;
using Windows.Graphics;

namespace Pivot.App.Views;

/// <summary>
/// One game's score in the corner of the screen, on top of other windows and without a title bar or a taskbar button. A click opens
/// the game in Pivot, dragging moves the window. <see cref="MiniPlayers"/> opens, fills and closes it.
/// </summary>
public sealed partial class ScoreWindow : Window, IGameWindow
{
    private const double Wide = 320, High = 136, HintHigh = 32;
    private const int DragAfter = 5; // pixels: less is a click with an unsteady hand

    private readonly AppSettings _settings;
    private readonly Func<IReadOnlyList<ScoreChoice>> _choices;
    private readonly WindowMica? _mica;
    private (PointInt32 Pointer, PointInt32 Window)? _pressed;
    private readonly Func<IReadOnlyCollection<Place>> _others;
    private readonly Func<bool> _isAlone;
    private bool _dragged, _moved, _pointerOver, _menuOpen;
    private double _scale;
    private readonly ScoreWatch _watch = new();
    private ScoreCard? _card;
    private DateTimeOffset _gameSince; // when the game it shows was put in it
    private AppWindow? _near;
    private PopupHint? _hint; // the other game it mentions
    private bool _hintAbove;

    /// <param name="choices">The games the menu offers.</param>
    /// <param name="others">Where the other small windows are.</param>
    /// <param name="isAlone">Pivot has no main window, which otherwise gives the brushes their colour.</param>
    public ScoreWindow(AppSettings settings, Func<IReadOnlyList<ScoreChoice>> choices, Func<IReadOnlyCollection<Place>> others, Func<bool> isAlone)
    {
        (_settings, _choices, _others, _isAlone) = (settings, choices, others, isAlone);
        InitializeComponent();
        Title = "Pivot";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        }

        // The button handles these itself, hence handledEventsToo.
        OpenButton.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        OpenButton.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        OpenButton.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Released()), true);
        OpenButton.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => Released()), true);

        _mica = WindowMica.For(this);
        ApplyTheme();
        settings.PropertyChanged += OnSettingChanged;
        Accent.Repainted += ShowMica;
        Closed += (_, _) =>
        {
            settings.PropertyChanged -= OnSettingChanged;
            Accent.Repainted -= ShowMica;
            _mica?.Dispose();
        };
        Root.ActualThemeChanged += (_, _) => ShowColour();
        Root.Loaded += (_, _) =>
        {
            ShowColour();
            _scale = Root.XamlRoot.RasterizationScale;
            Root.XamlRoot.Changed += (root, _) =>
            {
                if (root.RasterizationScale == _scale) return; // dragged to a screen with another scaling
                _scale = root.RasterizationScale;
                AppWindow.Resize(new(Pixels(Wide), Pixels(High) + HintPixels));
            };
        };
    }

    Window IGameWindow.Window => this;

    /// <summary>The game was clicked.</summary>
    public event Action<string>? OpenWanted;

    /// <summary>The other game it mentions shouldn't be mentioned again.</summary>
    public event Action<string>? HintHidden;

    /// <summary>Another game was picked in the menu, or the one it mentions was clicked.</summary>
    public event Action<string>? SwitchWanted;

    /// <summary>Somebody pointed at it, moved it or opened its menu.</summary>
    public event Action? Used;

    /// <summary>Its game is played or postponed.</summary>
    public bool IsOver => _card is { IsOver: true };

    // ---- Window ----

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointInt32 point);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint window, ref PointInt32 point);

    private int Pixels(double size) => (int)Math.Round(size * GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0);

    /// <summary>Opens at the place picked in Settings. The window in front keeps the focus.</summary>
    /// <param name="near">Pivot's window: a fixed place is on its screen.</param>
    public void ShowNear(AppWindow near)
    {
        _near = near;
        ToPlace();
        AppWindow.Show(activateWindow: false);
        StayOnTop();
    }

    /// <summary>Where the score is now: the window without the line about another game.</summary>
    public Place At => new(AppWindow.Position.X, AppWindow.Position.Y + (_hintAbove ? HintPixels : 0), AppWindow.Size.Width, AppWindow.Size.Height - HintPixels);

    private int HintPixels => _hint is null ? 0 : Pixels(HintHigh);

    /// <summary>Puts the score here. The line about another game goes above it in the lower half of the screen and below it in the upper
    /// one, so there is always room and the score itself stays where it is when the line comes or goes.</summary>
    private void Lay(Place at)
    {
        var area = Area(DisplayArea.GetFromPoint(new(at.X + at.Width / 2, at.Y + at.Height / 2), DisplayAreaFallback.Nearest));
        _hintAbove = _hint is not null && at.Y + at.Height / 2 > area.Y + area.Height / 2;
        Grid.SetRow(Hint, _hintAbove ? 0 : 2);
        Hint.BorderThickness = _hintAbove ? new(0, 0, 0, 1) : new(0, 1, 0, 0);
        AppWindow.MoveAndResize(new(at.X, at.Y - (_hintAbove ? HintPixels : 0), at.Width, at.Height + HintPixels));
    }

    /// <summary>Pointed at, being moved or with its menu open: not the moment to replace it.</summary>
    public bool InUse => _pointerOver || _menuOpen || _pressed is not null;

    private const int NoTransitions = 3, Cloak = 13; // DWMWA_TRANSITIONS_FORCEDISABLED, DWMWA_CLOAK

    private const int ExtendedStyle = -20, TopMost = 8; // GWL_EXSTYLE, WS_EX_TOPMOST

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(nint window, int index);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    /// <summary>
    /// In a Pivot that starts as the popup alone, IsAlwaysOnTop often does nothing while the window is made, though it says true:
    /// other windows would cover the popup. Off and on again once it is shown, it works.
    /// </summary>
    private void StayOnTop()
    {
        if ((GetWindowLongW(WinRT.Interop.WindowNative.GetWindowHandle(this), ExtendedStyle) & TopMost) != 0) return;
        if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
        presenter.IsAlwaysOnTop = false;
        presenter.IsAlwaysOnTop = true;
    }

    /// <summary>
    /// Takes the place of another copy's popup, so that nothing seems to happen: out of sight until it is drawn, as it would be black
    /// for a moment, and without the animation Windows opens windows with.
    /// </summary>
    public async Task ShowAtAsync(Place at)
    {
        var window = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _near = AppWindow;
        AppWindow.Move(new(at.X, at.Y)); // onto that screen first, so its scaling counts
        Lay(at);
        Set(NoTransitions, 1);
        Set(Cloak, 1);
        AppWindow.Show(activateWindow: false);
        StayOnTop();
        await Task.Delay(300);
        Set(Cloak, 0);
        await Task.Delay(100);
        Set(NoTransitions, 0);

        void Set(int attribute, int value) => _ = DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
    }

    private void ToPlace()
    {
        if (_near is null) return;
        var last = _settings.PopupPlace == PopupPlaces.Last;
        var left = last ? _settings.PopupLeftAt : null;
        // The screen it was left on, unless that is no longer there.
        var screen = left is { } l ? DisplayArea.GetFromPoint(new(l.ScreenX, l.ScreenY), DisplayAreaFallback.None) : null;
        var area = Area(screen ?? DisplayArea.GetFromWindowId(_near.Id, DisplayAreaFallback.Nearest));
        AppWindow.Move(new(area.X, area.Y)); // onto that screen first, so its scaling counts
        var place = left is { } spot ? spot.On(area, Pixels(Wide), Pixels(High))
            : PopupPlaces.Next(last ? PopupPlaces.BottomRight : _settings.PopupPlace, area, Pixels(Wide), Pixels(High), Pixels(8), _others());
        Lay(place);
    }

    private static Place Area(DisplayArea screen) => new(screen.WorkArea.X, screen.WorkArea.Y, screen.WorkArea.Width, screen.WorkArea.Height);

    public void BringBack()
    {
        AppWindow.Show(activateWindow: false);
        AppWindow.MoveInZOrderAtTop();
    }

    private void OnSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.Theme)) ApplyTheme();
        if (e.PropertyName == nameof(AppSettings.PopupPlace)) ToPlace();
    }

    private void ApplyTheme() => Root.RequestedTheme = MainWindow.ThemeOf(_settings);

    private void ShowColour()
    {
        if (_isAlone()) Accent.Repaint(_settings.Colour, Root.ActualTheme == ElementTheme.Dark);
        ShowMica();
    }

    private void ShowMica() => _mica?.Show(Root.ActualTheme == ElementTheme.Dark);

    // ---- Clicking and dragging ----

    /// <summary>Where on the screen the pointer was at this event. While dragging, a mouse is asked directly instead: the window moves
    /// under it. Not before: when Pivot is busy the event comes late, and the mouse may be elsewhere by then.</summary>
    private PointInt32 OnScreen(PointerRoutedEventArgs e)
    {
        if (_dragged && e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && GetCursorPos(out var cursor)) return cursor;
        var origin = new PointInt32();
        ClientToScreen(WinRT.Interop.WindowNative.GetWindowHandle(this), ref origin);
        var at = e.GetCurrentPoint(null).Position;
        return new(origin.X + Pixels(at.X), origin.Y + Pixels(at.Y));
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        Used?.Invoke();
        _dragged = false;
        _pressed = e.GetCurrentPoint(null).Properties.IsLeftButtonPressed ? (OnScreen(e), AppWindow.Position) : null;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pressed is not { } from) return;
        var now = OnScreen(e);
        var (x, y) = (now.X - from.Pointer.X, now.Y - from.Pointer.Y);
        if (!_dragged && Math.Abs(x) < DragAfter && Math.Abs(y) < DragAfter) return;
        _dragged = _moved = true;
        AppWindow.Move(new(from.Window.X + x, from.Window.Y + y));
    }

    /// <summary>The end of a press, which may come twice. After a drag, where it is now is remembered.</summary>
    private void Released()
    {
        _pressed = null;
        if (!_moved) return;
        _moved = false;
        Used?.Invoke();
        var area = Area(DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest));
        _settings.PopupLeftAt = PopupSpot.Of(area, At);
    }

    private void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        if (_dragged) _dragged = false; // the end of a drag; the next click may come from the keyboard, without a press
        else if (_card is { } card) OpenWanted?.Invoke(card.GameId);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    // ---- The tools and the menu ----

    private void Root_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        Used?.Invoke();
        ShowTools(over: true);
    }

    private void Root_PointerExited(object sender, PointerRoutedEventArgs e) => ShowTools(over: false);

    private void Tools_FocusChanged(object sender, RoutedEventArgs e) => ShowTools(_pointerOver);

    private void ShowTools(bool over)
    {
        _pointerOver = over;
        var keyboard = new Control[] { MenuButton, CloseButton }.Any(b => b.FocusState == FocusState.Keyboard);
        Tools.Opacity = over || keyboard || _menuOpen ? 1 : 0;
    }

    private void MenuButton_Click(object sender, RoutedEventArgs e) => ShowMenu(MenuButton, null);

    private void Root_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        args.Handled = true;
        ShowMenu(Root, args.TryGetPosition(Root, out var at) ? at : null);
    }

    private void ShowMenu(FrameworkElement at, Windows.Foundation.Point? position)
    {
        Used?.Invoke();
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false }; // it is taller than the window
        IReadOnlyList<ScoreChoice> choices = [];
        try { choices = _choices(); }
        catch (Exception ex) { App.Log(ex, "Reading the day's games for the score popup failed"); }
        foreach (var choice in choices)
        {
            var item = new RadioMenuFlyoutItem { Text = choice.Teams, KeyboardAcceleratorTextOverride = choice.Status, IsChecked = choice.GameId == _card?.GameId, GroupName = "Games" };
            AutomationProperties.SetName(item, $"{choice.Teams}, {choice.Status}");
            item.Click += (_, _) => { if (choice.GameId != _card?.GameId) SwitchWanted?.Invoke(choice.GameId); };
            menu.Items.Add(item);
        }
        if (choices.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        var open = new MenuFlyoutItem { Text = "Open in Pivot" };
        open.Click += (_, _) => { if (_card is { } card) OpenWanted?.Invoke(card.GameId); };
        menu.Items.Add(open);
        var close = new MenuFlyoutItem { Text = "Close" };
        close.Click += (_, _) => Close();
        menu.Items.Add(close);
        menu.Closed += (_, _) => { _menuOpen = false; ShowTools(_pointerOver); };
        _menuOpen = true;
        menu.ShowAt(at, new FlyoutShowOptions { Position = position });
    }

    // ---- Content ----

    /// <summary>Takes over the game as it is now.</summary>
    public void Show(GameViewModel game, GameShots shots, bool hasCharts)
    {
        if (ScoreCard.From(game) is not { } card) return;
        var news = _watch.Look(card, game.Teams); // before the next line: a name can come without anything else new
        if (_card?.GameId != card.GameId)
        {
            _gameSince = DateTimeOffset.UtcNow;
            foreach (var part in new UIElement[] { AwayGlow, HomeGlow, AwayNews, HomeNews }) Controls.Motion.EndGlow(part, 0);
            foreach (var part in new UIElement[] { AwayTop, HomeTop }) Controls.Motion.EndGlow(part, 1);
        }
        // Just opened, the box score may be a basket ahead of the scoreboard: that isn't news.
        if (DateTimeOffset.UtcNow - _gameSince > TimeSpan.FromSeconds(5))
        {
            Tell(news.Away, AwayGlow, AwayBefore, AwayScore, AwayTop, AwayNews, AwayScorer, AwayThen);
            Tell(news.Home, HomeGlow, HomeBefore, HomeScore, HomeTop, HomeNews, HomeScorer, HomeThen);
        }
        if (card == _card) return;
        _card = card;
        Title = $"{card.Away.Abbr} \u2013 {card.Home.Abbr} \u2013 Pivot";
        Surface.SetGame(card.Home.TeamId, card.Away.TeamId, card.Season);
        StatusText.Text = card.Status;
        LiveDot.Visibility = card.IsLive ? Visibility.Visible : Visibility.Collapsed;
        ShowTeam(card.Away, card.Season, AwayLogo, AwayAbbr, AwayScore, AwayLeader, AwayLine);
        ShowTeam(card.Home, card.Season, HomeLogo, HomeAbbr, HomeScore, HomeLeader, HomeLine);
        AutomationProperties.SetName(OpenButton, $"{Spoken(card.Away)} at {Spoken(card.Home)}, {card.Status}, open in Pivot");
    }

    /// <summary>Mentions another game, or none. One that has just become close lights up, unless the popup is only opening.</summary>
    public void ShowHint(PopupHint? hint)
    {
        if (hint == _hint || _pressed is not null) return; // while it is dragged its size stays; this is asked again soon
        var (at, before) = (At, _hint);
        _hint = hint;
        if (hint is not null)
        {
            (HintLabel.Text, HintTeams.Text, HintStatus.Text) = (hint.Label, hint.Teams, hint.Status);
            AutomationProperties.SetName(HintButton, $"{hint.Label}: {hint.Teams}, {hint.Status}, show this game here");
        }
        if ((hint is null) != (before is null))
        {
            Hint.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
            Lay(at);
        }
        if (hint is null) Controls.Motion.EndGlow(HintGlow, 0);
        else if (AppWindow.IsVisible && hint.Kind == HintKind.Close && (before?.Kind, before?.GameId) != (hint.Kind, hint.GameId)) Controls.Motion.Glow(HintGlow, 0.16);
    }

    private void HintButton_Click(object sender, RoutedEventArgs e)
    {
        if (_hint is { } hint) SwitchWanted?.Invoke(hint.GameId);
    }

    private void HideHintButton_Click(object sender, RoutedEventArgs e)
    {
        Used?.Invoke();
        if (_hint is { } hint) HintHidden?.Invoke(hint.GameId);
    }

    /// <summary>The team's row lights up, its new score, set right after this, pushes the old one out, and for as long as the light is on
    /// the scorer stands where the top scorer is. The plus sign tells them apart when they are the same player.</summary>
    private static void Tell(TeamNews news, Border glow, TextBlock before, TextBlock score, StackPanel top, StackPanel scorer, TextBlock first, TextBlock second)
    {
        if (!news.IsNews) return;
        Controls.Motion.Glow(glow, 0.16);
        if (news.Scored)
        {
            (before.Text, before.Style) = (score.Text, score.Style);
            Controls.Motion.Replace(before, score);
        }
        if (news.Lines is not [var one, var two]) return;
        Write(first, one);
        Write(second, two);
        Controls.Motion.Glow(top, 0, rest: 1, back: (2650, 3150)); // one after the other: two texts at once can't be read
        Controls.Motion.Glow(scorer, 1, back: (2150, 2650));
        Controls.Motion.Rise(scorer);

        static void Write(TextBlock text, (string Plus, string Text) line)
        {
            text.Inlines.Clear();
            if (line.Plus.Length > 0) text.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = line.Plus + "  ", FontWeight = Microsoft.UI.Text.FontWeights.Bold });
            text.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = line.Text });
        }
    }

    private static string Spoken(ScoreTeam team) => team.Pts is { } pts ? $"{team.Name} {pts}" : team.Name;

    private void ShowTeam(ScoreTeam team, string season, Controls.TeamLogo logo, TextBlock abbr, TextBlock score, TextBlock leader, TextBlock line)
    {
        (logo.TeamId, logo.Season, logo.Abbreviation) = (team.TeamId, season, team.Abbr);
        abbr.Text = team.Abbr;
        score.Text = team.Pts?.ToString(CultureInfo.InvariantCulture) ?? "";
        score.Style = (Style)Root.Resources[team.Lost ? "LostScoreStyle" : "ScoreStyle"];
        // Until someone has scored there is room for the team's whole name.
        leader.Text = team.Leader?.Name ?? team.Name;
        line.Text = team.LeaderLine;
        line.Visibility = team.Leader is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
