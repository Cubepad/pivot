using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pivot.App.Controls;

/// <summary>
/// Asks for all the width it is offered, up to its MaxWidth, and gives it to its one child. The title bar centres its
/// content at the content's own size, so a plain stretching search box would sit at its narrow natural width; inside this
/// panel it is as wide as the space allows (600 px at most) and still centred, leaving the title bar draggable beside it.
/// </summary>
public sealed partial class FillWidthPanel : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        var child = Children.Count > 0 ? Children[0] : null;
        child?.Measure(availableSize);
        var desired = child?.DesiredSize ?? new Size(0, 0);
        // availableSize is already capped by MaxWidth; infinite only if a parent measures us unconstrained.
        var width = double.IsInfinity(availableSize.Width) ? desired.Width : availableSize.Width;
        return new Size(width, desired.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count > 0) Children[0].Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        return finalSize;
    }
}
