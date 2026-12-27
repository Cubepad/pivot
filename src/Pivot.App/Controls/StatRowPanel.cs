using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Layout;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// One row of a stat table: the first child is the name, the others are number cells that share the rest of the width
/// (<see cref="StatRowMath"/>). Collapsed cells take no column, so a header and its rows line up as long as they
/// collapse the same ones and are equally wide. The cells are equal, or in the proportions of <see cref="Widths"/>.
/// </summary>
public sealed partial class StatRowPanel : Panel
{
    /// <summary>The least the name column gets while the cells still fit; a header and its rows must share it.</summary>
    public double MinName { get; set { if (field == value) return; field = value; InvalidateMeasure(); } } = StatRowMath.MinName;

    /// <summary>The least width of every cell, collapsed ones too; null for equal cells.</summary>
    public IReadOnlyList<double>? Widths { get; set { if (ReferenceEquals(field, value)) return; field = value; InvalidateMeasure(); } }

    /// <summary>The visible cells with their widths, and what is left for the name.</summary>
    private (double Name, List<(UIElement Cell, double Width)> Cells) Fit(double width)
    {
        var cells = new List<(UIElement Cell, double Width)>(Children.Count);
        for (var i = 1; i < Children.Count; i++)
            if (Children[i].Visibility == Visibility.Visible) cells.Add((Children[i], Widths is { } w && i <= w.Count ? w[i - 1] : StatRowMath.MinCell));
        if (Widths is null)
        {
            var (rest, equal) = StatRowMath.Fit(width, cells.Count, MinName);
            return (rest, cells.ConvertAll(c => (c.Cell, equal)));
        }
        var (name, factor) = StatRowMath.Fit(width, cells.Sum(c => c.Width), MinName);
        return (name, cells.ConvertAll(c => (c.Cell, c.Width * factor)));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return new Size(0, 0);
        var (name, cells) = Fit(availableSize.Width);
        var width = name + cells.Sum(c => c.Width);
        Children[0].Measure(new Size(name, availableSize.Height));
        var height = Children[0].DesiredSize.Height;
        foreach (var (cell, wide) in cells)
        {
            cell.Measure(new Size(wide, availableSize.Height));
            height = Math.Max(height, cell.DesiredSize.Height);
        }
        // Collapsed ones too: one that was never measured does not make this panel measure again when it is shown.
        foreach (var c in Children)
            if (c.Visibility == Visibility.Collapsed) c.Measure(new Size(0, 0));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0) return finalSize;
        var (name, cells) = Fit(finalSize.Width);
        Children[0].Arrange(new Rect(0, 0, name, finalSize.Height));
        var x = name;
        foreach (var (cell, wide) in cells)
        {
            cell.Arrange(new Rect(x, 0, wide, finalSize.Height));
            x += wide;
        }
        return finalSize;
    }
}
