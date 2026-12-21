using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Pivot.Core.Layout;
using Pivot.Core.ViewModels;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// A game card's hover and focus preview. After <see cref="CardGrowth.Delay"/> of mouse or pen hover, or keyboard focus,
/// a played game with a flow grows by <see cref="CardGrowth.Scale"/> in place (raised above its neighbours, without
/// moving them) and cross-fades its status into the flow sparkline. A played game without a flow asks for one and grows
/// when it arrives, if the pointer or focus is still there. Touch never previews.
/// </summary>
internal sealed class CardPreview
{
    private readonly FrameworkElement _card;       // the element placed in the grid: it grows and is raised
    private readonly Control _focusTarget;         // the focusable surface: its focus state and help text
    private readonly UIElement _status;
    private readonly UIElement _sparkline;
    private readonly Func<GameListItem?> _game;
    private readonly Action<string> _flowWanted;
    private static readonly Windows.UI.ViewManagement.UISettings Settings = new();
    private readonly ScaleTransform _scale = new() { ScaleX = 1, ScaleY = 1 };
    private DispatcherQueueTimer? _timer;
    private Storyboard? _board;
    private bool _pointerOver, _keyboardFocus, _pending, _grown;

    public CardPreview(FrameworkElement card, Control focusTarget, UIElement status, UIElement sparkline,
        Func<GameListItem?> game, Action<string> flowWanted)
    {
        (_card, _focusTarget, _status, _sparkline, _game, _flowWanted) = (card, focusTarget, status, sparkline, game, flowWanted);
        _card.RenderTransform = _scale;

        // handledEventsToo: the inner card handles its own pointer states and must not hide them from the preview.
        _card.AddHandler(UIElement.PointerEnteredEvent, new PointerEventHandler(OnPointerEntered), true);
        _card.AddHandler(UIElement.PointerExitedEvent, new PointerEventHandler(OnPointerLeft), true);
        _card.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnPointerLeft), true);
        _focusTarget.GotFocus += OnGotFocus;
        _focusTarget.LostFocus += OnLostFocus;
        _card.Unloaded += (_, _) =>
        {
            _pointerOver = _keyboardFocus = false;
            Reset();
        };
    }

    private bool IsWanted => _pointerOver || _keyboardFocus;

    // ---- Arming ----

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch) return;
        _pointerOver = true;
        Arm();
    }

    private void OnPointerLeft(object sender, PointerRoutedEventArgs e)
    {
        _pointerOver = false;
        if (!IsWanted) Disarm(); // keyboard focus may still hold the preview
    }

    private void OnGotFocus(object sender, RoutedEventArgs e)
    {
        if (_focusTarget.FocusState != FocusState.Keyboard) return;
        _keyboardFocus = true;
        Arm();
    }

    private void OnLostFocus(object sender, RoutedEventArgs e)
    {
        _keyboardFocus = false;
        if (!IsWanted) Disarm(); // the pointer may still hold the preview
    }

    /// <summary>A click opens the game: drop the preview.</summary>
    public void OnClick() => Disarm();

    private void Arm()
    {
        if (_grown || _pending) return;
        if (_timer is null)
        {
            _timer = _card.DispatcherQueue.CreateTimer();
            _timer.Interval = CardGrowth.Delay;
            _timer.IsRepeating = false;
            _timer.Tick += (_, _) => OnDelayPassed();
        }
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>Stops the delay, forgets a pending request and shrinks.</summary>
    private void Disarm()
    {
        _timer?.Stop();
        _pending = false;
        Shrink(animate: true);
    }

    private void OnDelayPassed()
    {
        if (!IsWanted || _game() is not { } g || !GameRows.CanPreview(g)) return;
        if (g.Sparkline is null)
        {
            _pending = true;
            _flowWanted(g.GameId);
        }
        else Grow();
    }

    // ---- Game changes ----

    /// <summary>Called by the card after it shows a new item; <paramref name="previous"/> is the item it showed before.</summary>
    public void OnGameChanged(GameListItem? previous, GameListItem? current)
    {
        if (current is null || previous is null || previous.GameId != current.GameId)
        {
            Reset(); // a different game (a recycled card): start over at rest
            return;
        }
        var canShow = GameRows.CanPreview(current) && current.Sparkline is not null;
        if (_pending)
        {
            _pending = false;
            if (canShow && IsWanted) Grow();
        }
        else if (_grown)
        {
            if (canShow) UpdateHelpText();
            else Shrink(animate: true);
        }
    }

    // ---- Grow and shrink ----

    private void Grow()
    {
        _grown = true;
        Canvas.SetZIndex(_card, 1);
        var origin = (X: 0.5, Y: 0.5);
        if (VisualTreeHelper.GetParent(_card) is FrameworkElement grid)
        {
            var at = _card.TransformToVisual(grid).TransformPoint(new Point(0, 0));
            origin = CardGrowth.Origin(at.X, at.Y, _card.ActualWidth, _card.ActualHeight, grid.ActualWidth, grid.ActualHeight);
        }
        _card.RenderTransformOrigin = new Point(origin.X, origin.Y);
        Animate(CardGrowth.Scale, statusOpacity: 0, sparklineOpacity: 1, animate: true);
        UpdateHelpText();
    }

    private void Shrink(bool animate)
    {
        if (!_grown) return;
        _grown = false;
        _focusTarget.ClearValue(AutomationProperties.HelpTextProperty);
        Animate(1, statusOpacity: 1, sparklineOpacity: 0, animate);
    }

    /// <summary>Back to rest at once, without animating.</summary>
    private void Reset()
    {
        _timer?.Stop();
        _pending = false;
        _grown = false;
        _focusTarget.ClearValue(AutomationProperties.HelpTextProperty);
        Animate(1, statusOpacity: 1, sparklineOpacity: 0, animate: false);
    }

    /// <summary>Narrator reads the final margin (the sparkline's own accessible name) while the flow shows.</summary>
    private void UpdateHelpText() =>
        AutomationProperties.SetHelpText(_focusTarget, AutomationProperties.GetName(_sparkline));

    private void Animate(double scale, double statusOpacity, double sparklineOpacity, bool animate)
    {
        if (_board is { } running)
        {
            // Carry on from where the running animation is, not from where it started.
            // Pause first: these are independent animations, and pausing brings their current values to the UI thread.
            running.Pause();
            var (s, o, p) = (_scale.ScaleX, _status.Opacity, _sparkline.Opacity);
            _board = null;
            running.Stop();
            _scale.ScaleX = _scale.ScaleY = s;
            _status.Opacity = o;
            _sparkline.Opacity = p;
        }
        var growing = scale > 1;
        if (!animate || !Settings.AnimationsEnabled)
        {
            SetEnd(scale, statusOpacity, sparklineOpacity, growing);
            return;
        }

        var board = new Storyboard();
        Add(board, _scale, "ScaleX", scale);
        Add(board, _scale, "ScaleY", scale);
        Add(board, _status, "Opacity", statusOpacity);
        Add(board, _sparkline, "Opacity", sparklineOpacity);
        board.Completed += (_, _) =>
        {
            if (_board != board) return; // superseded by a later animation
            _board = null;
            SetEnd(scale, statusOpacity, sparklineOpacity, growing);
            board.Stop(); // release the held values: the local values now match them
        };
        _board = board;
        board.Begin();
    }

    /// <summary>The end values, held as local values (stopping a storyboard drops its animated values).</summary>
    private void SetEnd(double scale, double statusOpacity, double sparklineOpacity, bool growing)
    {
        _scale.ScaleX = _scale.ScaleY = scale;
        _status.Opacity = statusOpacity;
        _sparkline.Opacity = sparklineOpacity;
        if (!growing) Canvas.SetZIndex(_card, 0);
    }

    private static void Add(Storyboard board, DependencyObject target, string property, double to)
    {
        var anim = new DoubleAnimation
        {
            To = to,
            Duration = new Duration(CardGrowth.Duration),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, property);
        board.Children.Add(anim);
    }
}
