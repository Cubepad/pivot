using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>An ItemsRepeater layout with its items in equal columns that fill the width: all on one row, or on more when they
/// would be narrower than <see cref="MinColumn"/>.</summary>
public sealed partial class EqualColumnsLayout : NonVirtualizingLayout
{
    /// <summary>Space between columns.</summary>
    public double Spacing { get; set; } = 16;

    /// <summary>The narrowest a column gets before the items wrap; 0 never wraps.</summary>
    public double MinColumn { get; set; }

    private double ColumnWidth(double width, int count) => Math.Max(0, (width - Spacing * (count - 1)) / count);

    /// <summary>Items per row. Rows are kept even: four items go two and two, never three and one.</summary>
    private int Columns(double width, int count)
    {
        var columns = count;
        while (columns > 1 && (ColumnWidth(width, columns) < MinColumn || (columns < count && count % columns == 1 && count % 2 == 0))) columns--;
        return columns;
    }

    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        var children = context.Children;
        if (children.Count == 0) return new Size(0, 0);
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : children.Count * 120;
        var columns = Columns(width, children.Count);
        var column = ColumnWidth(width, columns);
        foreach (var c in children) c.Measure(new Size(column, double.PositiveInfinity));
        var rows = children.Chunk(columns).ToList();
        return new Size(width, rows.Sum(r => r.Max(c => c.DesiredSize.Height)) + Spacing * (rows.Count - 1));
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        var children = context.Children;
        if (children.Count == 0) return finalSize;
        var columns = Columns(finalSize.Width, children.Count);
        var column = ColumnWidth(finalSize.Width, columns);
        var y = 0.0;
        foreach (var row in children.Chunk(columns))
        {
            var height = columns >= children.Count ? finalSize.Height : row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Length; i++) row[i].Arrange(new Rect(i * (column + Spacing), y, column, height));
            y += height + Spacing;
        }
        return finalSize;
    }
}
