using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>A row of controls, centred on each other, that continues on a new line when the width runs out.</summary>
public sealed partial class WrapRow : Panel
{
    public double Spacing { get; set; } = 12;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        return Place(availableSize.Width, null);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize.Width, (child, rect) => child.Arrange(rect));
        return finalSize;
    }

    private Size Place(double width, Action<UIElement, Rect>? arrange)
    {
        double y = 0, widest = 0;
        for (var i = 0; i < Children.Count;)
        {
            double x = 0, height = 0;
            var first = i;
            for (; i < Children.Count && (i == first || x + Children[i].DesiredSize.Width <= width); i++)
            {
                x += Children[i].DesiredSize.Width + Spacing;
                height = Math.Max(height, Children[i].DesiredSize.Height);
            }
            widest = Math.Max(widest, x - Spacing);
            if (arrange is not null)
            {
                x = 0;
                foreach (var child in Children.Skip(first).Take(i - first))
                {
                    var size = child.DesiredSize;
                    arrange(child, new Rect(x, y + (height - size.Height) / 2, size.Width, size.Height));
                    x += size.Width + Spacing;
                }
            }
            y += height + Spacing;
        }
        return new Size(widest, Math.Max(0, y - Spacing));
    }
}
