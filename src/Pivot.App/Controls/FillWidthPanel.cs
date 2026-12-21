using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pivot.App.Controls;

/// <summary>
/// Holds the title bar's search box. The title bar centres its content at the content's own size in the gap between its
/// headers, so a plain stretching box would sit at its narrow natural width, centred on the gap rather than the window.
/// This panel makes the box as wide as the room allows (up to <see cref="BoxMaxWidth"/>), and moves it sideways by
/// <see cref="Shift"/> so it is centred on the window: it reports the box's width plus twice the shift, and places the
/// box at one end of that. The title bar stays draggable beyond the panel on both sides.
/// </summary>
public sealed partial class FillWidthPanel : Panel
{
    /// <summary>Below this the box stops giving way and the shift shrinks instead.</summary>
    private const double MinBoxWidth = 240;

    public static readonly DependencyProperty BoxMaxWidthProperty = DependencyProperty.Register(
        nameof(BoxMaxWidth), typeof(double), typeof(FillWidthPanel),
        new PropertyMetadata(600.0, (d, _) => ((FillWidthPanel)d).InvalidateMeasure()));

    public static readonly DependencyProperty ShiftProperty = DependencyProperty.Register(
        nameof(Shift), typeof(double), typeof(FillWidthPanel),
        new PropertyMetadata(0.0, (d, _) => ((FillWidthPanel)d).InvalidateMeasure()));

    private double _appliedShift;
    private double _box;

    public double BoxMaxWidth
    {
        get => (double)GetValue(BoxMaxWidthProperty);
        set => SetValue(BoxMaxWidthProperty, value);
    }

    /// <summary>How far right (negative: left) of the gap's centre the window's centre is.</summary>
    public double Shift
    {
        get => (double)GetValue(ShiftProperty);
        set => SetValue(ShiftProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var child = Children.Count > 0 ? Children[0] : null;
        var room = availableSize.Width;
        if (double.IsInfinity(room) || double.IsNaN(room))
        {
            // Measured unconstrained: no gap to centre in, so just the box at its widest.
            child?.Measure(new Size(BoxMaxWidth, availableSize.Height));
            _appliedShift = 0;
            _box = Math.Min(BoxMaxWidth, child?.DesiredSize.Width ?? 0);
            return new Size(Math.Min(BoxMaxWidth, child?.DesiredSize.Width ?? 0), child?.DesiredSize.Height ?? 0);
        }

        var shift = double.IsNaN(Shift) ? 0 : Shift;
        var box = Math.Min(BoxMaxWidth, Math.Max(Math.Min(room, MinBoxWidth), room - 2 * Math.Abs(shift)));
        var limit = Math.Max(0, (room - box) / 2);
        _appliedShift = Math.Clamp(shift, -limit, limit);
        _box = box;
        child?.Measure(new Size(box, availableSize.Height));
        return new Size(box + 2 * Math.Abs(_appliedShift), child?.DesiredSize.Height ?? 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0) return finalSize;
        // The panel is centred on the gap, so its own centre is the gap's centre; the box's centre goes Shift beyond it.
        var box = Math.Min(_box, finalSize.Width);
        var x = Math.Clamp(finalSize.Width / 2 + _appliedShift - box / 2, 0, finalSize.Width - box);
        Children[0].Arrange(new Rect(x, 0, box, finalSize.Height));
        return finalSize;
    }
}
