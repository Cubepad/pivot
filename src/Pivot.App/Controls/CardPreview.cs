using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Layout;
using Pivot.Core.ViewModels;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// A game card's hover and focus preview. After <see cref="PreviewPlacement.Delay"/> of mouse or pen hover, or keyboard
/// focus, a <see cref="GamePreviewPanel"/> grows out of a played game's card, above everything else and without moving
/// it, and shrinks back into it afterwards. A game without a stored flow asks for one and fills it in when it arrives.
/// The panel covers the card, so it stays open while the pointer is over either. Touch never previews, and only one
/// preview is open at a time.
/// </summary>
internal sealed class CardPreview
{
    // Moving from the card onto the panel leaves one before entering the other: wait this long before closing.
    private static readonly TimeSpan LeaveGrace = TimeSpan.FromMilliseconds(80);
    private static CardPreview? s_open;

    /// <summary>The Game previews switch on the Settings page.</summary>
    public static bool Allowed { get; set; } = true;

    private readonly FrameworkElement _card;
    private readonly Control _focusTarget;         // the focusable surface: its focus state and help text
    private readonly Func<GameListItem?> _game;
    private readonly Func<string, Task<bool>> _requestFlow;
    private readonly Action _click;
    private DispatcherQueueTimer? _openTimer, _leaveTimer;
    private Popup? _popup;
    private StepScale? _host;
    private GamePreviewPanel? _panel;
    private XamlRoot? _root;
    private LayoutRect _from, _to;                 // the card and the panel, in window coordinates
    private bool _overCard, _overPanel, _keyboardFocus, _open, _loading;
    private int _version;                          // bumped by every open and close: late work for an older one is dropped

    public CardPreview(FrameworkElement card, Control focusTarget, Func<GameListItem?> game, Func<string, Task<bool>> requestFlow, Action click)
    {
        (_card, _focusTarget, _game, _requestFlow, _click) = (card, focusTarget, game, requestFlow, click);

        // handledEventsToo: the inner card handles its own pointer states and must not hide them from the preview.
        _card.AddHandler(UIElement.PointerEnteredEvent, new PointerEventHandler(OnCardEntered), true);
        _card.AddHandler(UIElement.PointerExitedEvent, new PointerEventHandler(OnCardLeft), true);
        _card.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnCardLeft), true);
        _focusTarget.GotFocus += (_, _) =>
        {
            if (_focusTarget.FocusState != FocusState.Keyboard) return;
            _keyboardFocus = true;
            Arm();
        };
        _focusTarget.LostFocus += (_, _) =>
        {
            _keyboardFocus = false;
            if (!IsWanted) Close(animate: true);
        };
        _focusTarget.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape || !_open) return;
            e.Handled = true;
            Close(animate: true);
        };
        _card.Unloaded += (_, _) => Reset();
    }

    private bool IsWanted => _overCard || _overPanel || _keyboardFocus;

    // ---- Opening and closing triggers ----

    private void OnCardEntered(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch) return;
        _overCard = true;
        Arm();
    }

    private void OnCardLeft(object sender, PointerRoutedEventArgs e)
    {
        _overCard = false;
        Left();
    }

    private void Left()
    {
        if (!_open)
        {
            if (!IsWanted) _openTimer?.Stop();
            return;
        }
        _leaveTimer ??= Timer(LeaveGrace, () => { if (!IsWanted) Close(animate: true); });
        _leaveTimer.Stop();
        _leaveTimer.Start();
    }

    private void Arm()
    {
        if (_open || !Allowed) return;
        _openTimer ??= Timer(PreviewPlacement.Delay, () => _ = OpenAsync());
        _openTimer.Stop();
        _openTimer.Start();
    }

    private DispatcherQueueTimer Timer(TimeSpan interval, Action action)
    {
        var timer = _card.DispatcherQueue.CreateTimer();
        timer.Interval = interval;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => action();
        return timer;
    }

    /// <summary>A click opens the game: drop the preview.</summary>
    public void OnClick() => Close(animate: false);

    /// <summary>Called by the card after it shows a new item; <paramref name="previous"/> is the item it showed before.</summary>
    public void OnGameChanged(GameListItem? previous, GameListItem? current)
    {
        if (current is null || previous is null || previous.GameId != current.GameId) Reset(); // a recycled card
        else if (_open) _ = FillAsync(current, _version);
    }

    private void Reset()
    {
        _overCard = _keyboardFocus = false;
        Close(animate: false);
    }

    // ---- The panel ----

    /// <summary>Reads the preview off the UI thread. A database failure just leaves its parts out.</summary>
    private static async Task<GamePreview> ReadAsync(GameListItem g)
    {
        var open = ((App)Application.Current).Services.GetRequiredService<Func<PivotDb>>();
        try
        {
            return await Task.Run(() =>
            {
                using var db = open();
                return GamePreviews.Load(db, g.GameId, g.AwayTeamId, g.HomeTeamId);
            });
        }
        catch (Exception)
        {
            return GamePreview.Empty;
        }
    }

    private async Task OpenAsync()
    {
        if (_open || !IsWanted || _game() is not { } g || !GameRows.CanPreview(g)) return;
        s_open?.Close(animate: false);
        s_open = this;
        _open = true;
        var version = ++_version;
        var preview = await ReadAsync(g);
        if (version != _version) return;
        if (!IsWanted || _card.XamlRoot is not { } root)
        {
            Close(animate: false);
            return;
        }

        _loading = preview.Flow == null;
        Build(root);
        _panel!.Show(g, preview, _loading);
        Place(root);
        Describe(preview);
        Animate(opening: true);
        if (!_loading) return;

        // The card gets the flow through its Game (OnGameChanged); this only learns of a failure.
        var arrived = false;
        try { arrived = await _requestFlow(g.GameId); }
        catch (Exception) { /* shown as "not available" */ }
        if (version != _version) return;
        _loading = false;
        if (_game() is { } now && (!arrived || now.Sparkline != null)) await FillAsync(now, version);
    }

    private async Task FillAsync(GameListItem g, int version)
    {
        var preview = await ReadAsync(g);
        if (version != _version || _panel is null) return;
        _panel.Show(g, preview, _loading && preview.Flow == null);
        Describe(preview);
    }

    private void Build(XamlRoot root)
    {
        if (_popup is null)
        {
            _panel = new GamePreviewPanel();
            _host = new StepScale { Children = { _panel } };
            ElementCompositionPreview.SetIsTranslationEnabled(_host, true);
            _popup = new Popup { Child = _host };
            _host.PointerEntered += (_, _) => _overPanel = true;
            _host.PointerExited += (_, _) =>
            {
                _overPanel = false;
                Left();
            };
            _host.Tapped += (_, _) =>
            {
                Close(animate: false);
                _click();
            };
            // The page can't scroll under the panel: get out of the way instead.
            _host.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) => Close(animate: true)), true);
        }
        _popup.XamlRoot = root;
        _host!.IsHitTestVisible = true;
        _panel!.RequestedTheme = _card.ActualTheme;
        _root = root;
        root.Changed += OnRootChanged;
        _card.EffectiveViewportChanged += OnCardMoved;
    }

    /// <summary>The window was resized: the panel no longer lines up.</summary>
    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Close(animate: false);

    /// <summary>The page was scrolled some other way (keyboard, scroll bar): close once the card has left its place.</summary>
    private void OnCardMoved(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        if (!_open || _popup is not { IsOpen: true }) return;
        var now = CardBounds();
        if (Math.Abs(now.X - _from.X) > 1 || Math.Abs(now.Y - _from.Y) > 1) Close(animate: false);
    }

    private Rect CardBounds() => _card.TransformToVisual(null).TransformBounds(new Rect(0, 0, _card.ActualWidth, _card.ActualHeight));

    private void Place(XamlRoot root)
    {
        var card = CardBounds();
        _from = new LayoutRect(card.X, card.Y, card.Width, card.Height);
        var host = _host!;
        // The page may be drawn a size up (StepScale); the panel, outside the page, matches it.
        host.FixedScale = _card.ActualWidth > 0 ? card.Width / _card.ActualWidth : 1;
        host.Width = PreviewPlacement.Width(card.Width, root.Size.Width);
        host.Height = double.NaN;
        if (!_popup!.IsOpen) // else it is still closing: carry on from where it is
        {
            var visual = ElementCompositionPreview.GetElementVisual(host);
            visual.StopAnimation("Opacity");
            visual.Opacity = 0; // until it is placed
            _popup.IsOpen = true;
        }
        host.Measure(new Size(host.Width, double.PositiveInfinity));
        _to = PreviewPlacement.Fit(_from, host.DesiredSize.Height, root.Size.Width, root.Size.Height, TitleBarHeight);
        host.Height = _to.Height;
        _popup.HorizontalOffset = _to.X;
        _popup.VerticalOffset = _to.Y;
    }

    private const double TitleBarHeight = 48;

    /// <summary>Narrator reads the top scorers while the preview shows.</summary>
    private void Describe(GamePreview preview)
    {
        var text = string.Join(", ", new[] { preview.Away, preview.Home }.OfType<TopPlayer>().Select(p => $"{p.Name} {p.Pts} points"));
        if (text.Length > 0) AutomationProperties.SetHelpText(_focusTarget, text);
    }

    private void Close(bool animate)
    {
        _openTimer?.Stop();
        _leaveTimer?.Stop();
        if (!_open) return;
        _open = _overPanel = _loading = false;
        _version++;
        if (s_open == this) s_open = null;
        if (_root is { } root) root.Changed -= OnRootChanged;
        _root = null;
        _card.EffectiveViewportChanged -= OnCardMoved;
        _focusTarget.ClearValue(AutomationProperties.HelpTextProperty);
        if (_popup is not { IsOpen: true }) return;
        _host!.IsHitTestVisible = false; // while it shrinks the pointer belongs to what is underneath
        if (animate) Animate(opening: false);
        else Hide();
    }

    private void Hide()
    {
        _popup!.IsOpen = false;
        var visual = ElementCompositionPreview.GetElementVisual(_host!);
        visual.StopAnimation("Scale");
        visual.StopAnimation("Translation");
        visual.Clip = null;
        visual.Scale = Vector3.One;
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
    }

    /// <summary>
    /// Grows the panel out of the card, or shrinks it back into it. At the card's end the whole panel is drawn as wide
    /// as the card and cut to the card's height, so what shows is its top (the logos and the score) over the card's own;
    /// it only fades there, close to the card, never while it is large.
    /// </summary>
    private void Animate(bool opening)
    {
        var visual = ElementCompositionPreview.GetElementVisual(_host!);
        if (!Motion.Enabled)
        {
            visual.Clip = null;
            visual.Opacity = 1;
            if (!opening) Hide();
            return;
        }

        const float Shadow = 40; // room for the open panel's shadow, which the clip would otherwise cut
        var version = _version;
        var compositor = visual.Compositor;
        var (width, height) = ((float)_to.Width, (float)_to.Height);
        var small = width > 0 ? (float)(_from.Width / _to.Width) : 1;
        var smallScale = new Vector3(small, small, 1);
        var smallOffset = new Vector3((float)(_from.X - _to.X), (float)(_from.Y - _to.Y), 0);
        var smallBottom = Math.Min(height, small > 0 ? (float)_from.Height / small : height);

        var clip = visual.Clip as RectangleClip;
        if (clip is null)
        {
            var radius = new Vector2(8);
            clip = opening
                ? compositor.CreateRectangleClip(0, 0, width, smallBottom, radius, radius, radius, radius)
                : compositor.CreateRectangleClip(-Shadow, -Shadow, width + Shadow, height + Shadow, radius, radius, radius, radius);
            visual.Clip = clip;
            if (opening)
            {
                visual.Scale = smallScale;
                visual.Properties.InsertVector3("Translation", smallOffset);
            }
        }
        var duration = opening ? PreviewPlacement.OpenDuration : PreviewPlacement.CloseDuration;
        // Opening settles gently; closing starts and ends softly, so the way back is as visible as the way in.
        var ease = opening
            ? compositor.CreateCubicBezierEasingFunction(new Vector2(0.25f, 0.35f), new Vector2(0.15f, 1))
            : compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0), new Vector2(0.2f, 1));

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        Edge("Left", opening ? -Shadow : 0);
        Edge("Top", opening ? -Shadow : 0);
        Edge("Right", opening ? width + Shadow : width);
        Edge("Bottom", opening ? height + Shadow : smallBottom);
        Move("Scale", opening ? Vector3.One : smallScale);
        Move("Translation", opening ? Vector3.Zero : smallOffset);
        var fade = compositor.CreateScalarKeyFrameAnimation();
        if (opening) fade.InsertKeyFrame(0.35f, 1);
        else fade.InsertExpressionKeyFrame(0.6f, "this.StartingValue");
        fade.InsertKeyFrame(1, opening ? 1 : 0);
        fade.Duration = duration;
        visual.StartAnimation("Opacity", fade);
        batch.End();
        batch.Completed += (_, _) =>
        {
            if (version != _version) return; // opened or closed again since
            if (opening) visual.Clip = null;
            else Hide();
        };

        void Edge(string property, float value)
        {
            var animation = compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(1, value, ease);
            animation.Duration = duration;
            clip.StartAnimation(property, animation);
        }

        void Move(string property, Vector3 value)
        {
            var animation = compositor.CreateVector3KeyFrameAnimation();
            animation.InsertKeyFrame(1, value, ease);
            animation.Duration = duration;
            visual.StartAnimation(property, animation);
        }
    }
}
