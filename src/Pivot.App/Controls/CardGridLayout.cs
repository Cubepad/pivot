using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Layout;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// An ItemsRepeater layout that fills the width with equal card columns (see <see cref="CardGridMath.Fit"/>), left-aligned.
/// Each row is as tall as its tallest card, and every card in the row is arranged at that height. Not virtualizing:
/// meant for tens of cards, not thousands.
/// </summary>
public sealed partial class CardGridLayout : NonVirtualizingLayout
{
    public static readonly DependencyProperty MinItemWidthProperty = Register(nameof(MinItemWidth), 320.0);
    public static readonly DependencyProperty MaxItemWidthProperty = Register(nameof(MaxItemWidth), 440.0);
    public static readonly DependencyProperty SpacingProperty = Register(nameof(Spacing), 12.0);

    private static DependencyProperty Register(string name, double fallback) =>
        DependencyProperty.Register(name, typeof(double), typeof(CardGridLayout),
            new PropertyMetadata(fallback, (d, _) => ((CardGridLayout)d).InvalidateMeasure()));

    /// <summary>The narrowest a card gets; it decides the column count.</summary>
    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }

    /// <summary>The widest a card gets.</summary>
    public double MaxItemWidth { get => (double)GetValue(MaxItemWidthProperty); set => SetValue(MaxItemWidthProperty, value); }

    /// <summary>Space between columns and between rows.</summary>
    public double Spacing { get => (double)GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    // What a measure pass decided, kept per repeater (each has its own context) so arrange uses the same columns.
    private sealed record Measured(CardGrid Grid, double[] RowHeights);

    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        var grid = CardGridMath.Fit(availableSize.Width, MinItemWidth, MaxItemWidth, Spacing);
        var children = context.Children;
        var rows = (children.Count + grid.Columns - 1) / grid.Columns;
        var heights = new double[rows];
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            child.Measure(new Size(grid.CardWidth, double.PositiveInfinity));
            var row = i / grid.Columns;
            heights[row] = Math.Max(heights[row], child.DesiredSize.Height);
        }
        context.LayoutState = new Measured(grid, heights);

        var used = Math.Min(grid.Columns, children.Count);
        var width = used == 0 ? 0 : used * grid.CardWidth + Spacing * (used - 1);
        var height = rows == 0 ? 0 : heights.Sum() + Spacing * (rows - 1);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        if (context.LayoutState is not Measured { Grid: var grid, RowHeights: var heights }) return finalSize;
        var children = context.Children;
        double y = 0;
        for (var i = 0; i < children.Count; i++)
        {
            var row = i / grid.Columns;
            var column = i % grid.Columns;
            if (row >= heights.Length) break; // children changed after measure; the next pass catches up
            if (column == 0 && row > 0) y += heights[row - 1] + Spacing;
            children[i].Arrange(new Rect(column * (grid.CardWidth + Spacing), y, grid.CardWidth, heights[row]));
        }
        return finalSize;
    }
}
