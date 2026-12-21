using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Pivot.App.Controls;

/// <summary>
/// A rounded card surface (style in Themes/Generic.xaml). With <see cref="IsClickable"/> it behaves like a button: it
/// takes keyboard focus, shows hover and press states, and raises <see cref="Click"/> on a left click, Enter or Space.
/// </summary>
public sealed partial class Card : ContentControl
{
    public static readonly DependencyProperty IsClickableProperty = DependencyProperty.Register(
        nameof(IsClickable), typeof(bool), typeof(Card), new PropertyMetadata(false, OnIsClickableChanged));

    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(
        nameof(Surface), typeof(UIElement), typeof(Card), new PropertyMetadata(null, (d, _) => ((Card)d).ApplySurface()));

    private Vector3Transition Give => field ??= new Vector3Transition { Duration = TimeSpan.FromMilliseconds(120) };
    private bool _pointerOver, _pointerPressed, _spacePressed;
    private Border? _surfaceHost;

    public Card()
    {
        DefaultStyleKey = typeof(Card);
        IsTabStop = false;
    }

    /// <summary>Whether the card is a button. Off by default: a plain card is a group, not a tab stop.</summary>
    public bool IsClickable { get => (bool)GetValue(IsClickableProperty); set => SetValue(IsClickableProperty, value); }

    /// <summary>Drawn behind the content, edge to edge inside the border and without the card's padding (e.g. a team surface).</summary>
    public UIElement? Surface { get => (UIElement?)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }

    /// <summary>A left click, or Enter or Space while focused; raised only when <see cref="IsClickable"/>.</summary>
    public event RoutedEventHandler? Click;

    private static void OnIsClickableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var card = (Card)d;
        card.IsTabStop = (bool)e.NewValue;
        if (!card.IsClickable) card._pointerPressed = card._spacePressed = false;
        card.UpdateState(false);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_surfaceHost != null) _surfaceHost.Child = null; // a re-applied template: let go of the surface first
        _surfaceHost = GetTemplateChild("SurfaceHost") as Border;
        ApplySurface();
        UpdateState(false);
    }

    private void ApplySurface()
    {
        if (_surfaceHost != null) _surfaceHost.Child = Surface;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CardAutomationPeer(this);

    internal void PerformClick()
    {
        if (IsClickable) Click?.Invoke(this, new RoutedEventArgs());
    }

    private void UpdateState(bool animate)
    {
        var state = !IsClickable ? "Normal"
            : _pointerPressed || _spacePressed ? "Pressed"
            : _pointerOver ? "PointerOver"
            : "Normal";
        VisualStateManager.GoToState(this, state, animate);

        // A pressed card gives a little.
        CenterPoint = new Vector3((float)ActualWidth / 2, (float)ActualHeight / 2, 0);
        ScaleTransition = animate && Motion.Enabled ? Give : null;
        Scale = state == "Pressed" ? new Vector3(0.98f, 0.98f, 1) : Vector3.One;
    }

    // ---- Pointer ----

    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        _pointerOver = true;
        UpdateState(true);
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        _pointerOver = false;
        UpdateState(true);
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsClickable || e.Handled) return;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        _pointerPressed = CapturePointer(e.Pointer);
        e.Handled = true;
        UpdateState(true);
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pointerPressed) return;
        _pointerPressed = false;
        // A release outside the card (after dragging off) cancels, as with a button.
        var at = e.GetCurrentPoint(this).Position;
        var inside = at.X >= 0 && at.Y >= 0 && at.X <= ActualWidth && at.Y <= ActualHeight;
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
        UpdateState(true);
        if (inside) PerformClick();
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pointerPressed = false;
        UpdateState(true);
    }

    protected override void OnPointerCanceled(PointerRoutedEventArgs e)
    {
        base.OnPointerCanceled(e);
        _pointerPressed = false;
        _pointerOver = false;
        UpdateState(true);
    }

    // ---- Keyboard: Enter clicks on key down, Space on key up, as a Button does ----

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsClickable || e.Handled) return;
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown) PerformClick(); // a held Enter clicks once, not on every repeat
        }
        else if (e.Key == VirtualKey.Space)
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown)
            {
                _spacePressed = true;
                UpdateState(true);
            }
        }
    }

    protected override void OnKeyUp(KeyRoutedEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key != VirtualKey.Space || !_spacePressed) return;
        _spacePressed = false;
        e.Handled = true;
        UpdateState(true);
        PerformClick();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        if (!_spacePressed) return;
        _spacePressed = false; // focus moved away mid-press: no click
        UpdateState(true);
    }
}

/// <summary>A Button (invokable) when the card is clickable, otherwise a Group. The name is AutomationProperties.Name.</summary>
public sealed partial class CardAutomationPeer(Card owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
{
    private Card Card => (Card)Owner;

    protected override string GetClassNameCore() => nameof(Card);

    protected override AutomationControlType GetAutomationControlTypeCore() =>
        Card.IsClickable ? AutomationControlType.Button : AutomationControlType.Group;

    protected override string GetNameCore()
    {
        var name = AutomationProperties.GetName(Card);
        return string.IsNullOrEmpty(name) ? base.GetNameCore() : name;
    }

    protected override object? GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Invoke && Card.IsClickable ? this : base.GetPatternCore(patternInterface);

    public void Invoke() => Card.PerformClick();
}
