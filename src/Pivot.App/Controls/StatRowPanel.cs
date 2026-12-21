using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Layout;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// One row of a stat table: the first child is the name, the others are number cells that share the rest of the width
/// (<see cref="StatRowMath"/>). Collapsed cells take no column, so a header and its rows line up as long as they
/// collapse the same ones and are equally wide.
/// </summary>
public sealed partial class StatRowPanel : Panel
{
    /// <summary>The least the name column gets while the cells still fit; a header and its rows must share it.</summary>
    public double MinName { get; set; } = StatRowMath.MinName;

    private IEnumerable<UIElement> Cells => Children.Skip(1).Where(c => c.Visibility == Visibility.Visible);

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return new Size(0, 0);
        var count = Cells.Count();
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : StatRowMath.MinWidth(count);
        var (name, cell) = StatRowMath.Fit(width, count, MinName);
        Children[0].Measure(new Size(name, availableSize.Height));
        var height = Children[0].DesiredSize.Height;
        foreach (var c in Children.Skip(1))
        {
            c.Measure(new Size(cell, availableSize.Height));
            height = Math.Max(height, c.DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0) return finalSize;
        var (name, cell) = StatRowMath.Fit(finalSize.Width, Cells.Count(), MinName);
        Children[0].Arrange(new Rect(0, 0, name, finalSize.Height));
        var x = name;
        foreach (var c in Cells)
        {
            c.Arrange(new Rect(x, 0, cell, finalSize.Height));
            x += cell;
        }
        return finalSize;
    }
}
