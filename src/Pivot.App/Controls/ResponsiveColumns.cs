using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Layout;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// Two children side by side (top-aligned, both as tall as the taller) when its own width is at least
/// <see cref="Breakpoint"/>, otherwise stacked with the first on top. Widths come from <see cref="ColumnLayout.Split"/>.
/// Collapsed children take no space; a lone visible child gets the full width. Unbounded width (a horizontal
/// ScrollViewer) gives one column.
/// With <see cref="FirstFollows"/> the first child is a list that scrolls by itself: beside the second it is exactly as tall as that,
/// and stacked it comes last, <see cref="StackedHeight"/> tall.
/// </summary>
public sealed partial class ResponsiveColumns : Panel
{
    public static readonly DependencyProperty BreakpointProperty = Register(nameof(Breakpoint), 1100.0);
    public static readonly DependencyProperty LeftFractionProperty = Register(nameof(LeftFraction), 0.5);
    public static readonly DependencyProperty ColumnSpacingProperty = Register(nameof(ColumnSpacing), 24.0);
    public static readonly DependencyProperty RowSpacingProperty = Register(nameof(RowSpacing), 16.0);

    /// <summary>The smallest width, in effective pixels, that shows two columns.</summary>
    public double Breakpoint
    {
        get => (double)GetValue(BreakpointProperty);
        set => SetValue(BreakpointProperty, value);
    }

    /// <summary>The first column's share of the width after spacing, clamped to [0.2, 0.8].</summary>
    public double LeftFraction
    {
        get => (double)GetValue(LeftFractionProperty);
        set => SetValue(LeftFractionProperty, value);
    }

    /// <summary>Space between the columns in two-column mode.</summary>
    public double ColumnSpacing
    {
        get => (double)GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    /// <summary>Space between the stacked children in one-column mode.</summary>
    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    /// <summary>The first child takes its height from the second instead of having one of its own.</summary>
    public bool FirstFollows { get; set; }

    /// <summary>The first child's height under the second, with <see cref="FirstFollows"/>.</summary>
    public double StackedHeight { get; set; } = 520;

    private static DependencyProperty Register(string name, double defaultValue) => DependencyProperty.Register(
        name, typeof(double), typeof(ResponsiveColumns),
        new PropertyMetadata(defaultValue, (d, _) => ((ResponsiveColumns)d).InvalidateMeasure()));

    /// <summary>The first and second children, or null where missing or collapsed.</summary>
    private (UIElement? First, UIElement? Second) Columns()
    {
#if DEBUG
        if (Children.Count > 2)
            throw new InvalidOperationException($"{nameof(ResponsiveColumns)} takes two children; it has {Children.Count}.");
#endif
        static UIElement? Visible(UIElement? e) => e is { Visibility: Visibility.Visible } ? e : null;
        return (Visible(Children.Count > 0 ? Children[0] : null), Visible(Children.Count > 1 ? Children[1] : null));
    }

    // The two-column split measure chose, or null when it chose one column. Arrange reuses it rather than
    // re-splitting its final width, so the children are arranged at the widths their heights were measured at,
    // and a panel measured at unbounded width (one column) is not arranged side by side when a horizontal
    // ScrollViewer then hands it its finite viewport width.
    private ColumnSplit? _twoColumnSplit;

    private ColumnSplit Split(double width) => ColumnLayout.Split(width, Breakpoint, LeftFraction, ColumnSpacing);

    protected override Size MeasureOverride(Size availableSize)
    {
        var (first, second) = Columns();
        // Collapsed children too: one that was never measured does not make this panel measure again when it is shown.
        foreach (var child in Children)
            if (child.Visibility == Visibility.Collapsed) child.Measure(availableSize);

        if (first is null || second is null)
        {
            _twoColumnSplit = null;
            var only = first ?? second;
            if (only is null) return new Size(0, 0);
            only.Measure(availableSize);
            return only.DesiredSize;
        }

        var split = Split(availableSize.Width);
        _twoColumnSplit = split.TwoColumns ? split : null;
        if (FirstFollows)
        {
            second.Measure(new Size(split.RightWidth, availableSize.Height));
            var below = second.DesiredSize;
            first.Measure(new Size(split.LeftWidth, split.TwoColumns ? below.Height : StackedHeight));
            return split.TwoColumns ? new Size(availableSize.Width, below.Height)
                : new Size(Math.Max(first.DesiredSize.Width, below.Width), below.Height + RowSpacing + StackedHeight);
        }
        if (split.TwoColumns)
        {
            first.Measure(new Size(split.LeftWidth, availableSize.Height));
            second.Measure(new Size(split.RightWidth, availableSize.Height));
            // Two columns only happen at a finite width, so this is never infinite.
            return new Size(availableSize.Width, Math.Max(first.DesiredSize.Height, second.DesiredSize.Height));
        }

        first.Measure(availableSize);
        second.Measure(availableSize);
        return new Size(
            Math.Max(first.DesiredSize.Width, second.DesiredSize.Width),
            first.DesiredSize.Height + RowSpacing + second.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (first, second) = Columns();

        if (first is null || second is null)
        {
            (first ?? second)?.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
            return finalSize;
        }

        if (_twoColumnSplit is { } split)
        {
            // The measured widths even if finalSize.Width differs (a width change re-measures, so only briefly):
            // a child arranged narrower than it was measured would wrap taller than its measured height and be
            // clipped at the bottom. Both at the row's height, so a stretching card fills it.
            var rowHeight = FirstFollows ? second.DesiredSize.Height : Math.Max(first.DesiredSize.Height, second.DesiredSize.Height);
            first.Arrange(new Rect(0, 0, split.LeftWidth, rowHeight));
            second.Arrange(new Rect(split.LeftWidth + ColumnSpacing, 0, split.RightWidth, rowHeight));
        }
        else if (FirstFollows)
        {
            var top = second.DesiredSize.Height;
            second.Arrange(new Rect(0, 0, finalSize.Width, top));
            first.Arrange(new Rect(0, top + RowSpacing, finalSize.Width, StackedHeight));
        }
        else
        {
            var firstHeight = first.DesiredSize.Height;
            first.Arrange(new Rect(0, 0, finalSize.Width, firstHeight));
            second.Arrange(new Rect(0, firstHeight + RowSpacing, finalSize.Width, second.DesiredSize.Height));
        }
        return finalSize;
    }
}
