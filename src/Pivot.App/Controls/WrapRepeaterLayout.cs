using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Layout;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// An ItemsRepeater layout that places items at their own size, left to right, wrapping onto a new line when the next
/// one would pass the width (see <see cref="WrapLayout.Place"/>). Not virtualizing: meant for a handful of items.
/// </summary>
public sealed partial class WrapRepeaterLayout : NonVirtualizingLayout
{
    /// <summary>Space between items on a line.</summary>
    public double Spacing { get; set; } = 8;

    /// <summary>Space between lines.</summary>
    public double LineSpacing { get; set; } = 8;

    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        foreach (var child in context.Children)
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        var placement = Place(context, availableSize.Width);
        return new Size(placement.Width, placement.Height);
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        // Any width from the flow's measured width up to the width it was measured at gives the same lines.
        var placement = Place(context, finalSize.Width);
        for (var i = 0; i < context.Children.Count; i++)
        {
            var child = context.Children[i];
            var at = placement.Positions[i];
            child.Arrange(new Rect(at.X, at.Y, child.DesiredSize.Width, child.DesiredSize.Height));
        }
        return finalSize;
    }

    private WrapPlacement Place(NonVirtualizingLayoutContext context, double width) => WrapLayout.Place(
        context.Children.Select(c => new ItemSize(c.DesiredSize.Width, c.DesiredSize.Height)).ToList(),
        width, Spacing, LineSpacing);
}
