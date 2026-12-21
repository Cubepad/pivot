using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Layout;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// Draws its one child larger: the child is laid out in the width and height divided by the scale, then drawn scaled
/// up, so it still fills the space and text stays sharp. By default the scale follows the width
/// (<see cref="ContentScale"/>), which is how every page steps up one size in a wide window.
/// </summary>
public sealed partial class StepScale : Panel
{
    private readonly ScaleTransform _transform = new();
    private double _fixed = double.NaN;

    /// <summary>A scale to use whatever the width; NaN to follow the width.</summary>
    public double FixedScale
    {
        get => _fixed;
        set
        {
            _fixed = value;
            InvalidateMeasure();
        }
    }

    private double ScaleFor(double width) => double.IsNaN(_fixed) ? ContentScale.For(width) : _fixed;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return new Size(0, 0);
        var scale = ScaleFor(availableSize.Width);
        Children[0].Measure(new Size(availableSize.Width / scale, availableSize.Height / scale));
        var wanted = Children[0].DesiredSize;
        return new Size(Math.Min(wanted.Width * scale, availableSize.Width), Math.Min(wanted.Height * scale, availableSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0) return finalSize;
        var scale = ScaleFor(finalSize.Width);
        if (_transform.ScaleX != scale) _transform.ScaleX = _transform.ScaleY = scale;
        if (Children[0].RenderTransform != _transform) Children[0].RenderTransform = _transform;
        Children[0].Arrange(new Rect(0, 0, finalSize.Width / scale, finalSize.Height / scale));
        return finalSize;
    }
}
