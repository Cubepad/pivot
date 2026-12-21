using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>An ItemsRepeater layout with every item on one row, in equal columns that fill the width.</summary>
public sealed partial class EqualColumnsLayout : NonVirtualizingLayout
{
    /// <summary>Space between columns.</summary>
    public double Spacing { get; set; } = 16;

    private double ColumnWidth(double width, int count) => Math.Max(0, (width - Spacing * (count - 1)) / count);

    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        var children = context.Children;
        if (children.Count == 0) return new Size(0, 0);
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : children.Count * 120;
        var column = ColumnWidth(width, children.Count);
        foreach (var c in children) c.Measure(new Size(column, double.PositiveInfinity));
        return new Size(width, children.Max(c => c.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        var children = context.Children;
        if (children.Count == 0) return finalSize;
        var column = ColumnWidth(finalSize.Width, children.Count);
        for (var i = 0; i < children.Count; i++)
            children[i].Arrange(new Rect(i * (column + Spacing), 0, column, finalSize.Height));
        return finalSize;
    }
}
