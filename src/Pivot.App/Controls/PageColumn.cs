using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// The page content column: its single child fills the width, with the height passed through. A page of running text
/// sets <see cref="MaxContentWidth"/> to keep lines readable; its content then stays at the left.
/// </summary>
public sealed partial class PageColumn : Panel
{
    public static readonly DependencyProperty MaxContentWidthProperty = DependencyProperty.Register(
        nameof(MaxContentWidth), typeof(double), typeof(PageColumn),
        new PropertyMetadata(double.PositiveInfinity, (d, _) => ((PageColumn)d).InvalidateMeasure()));

    public double MaxContentWidth
    {
        get => (double)GetValue(MaxContentWidthProperty);
        set => SetValue(MaxContentWidthProperty, value);
    }

    private UIElement? Child
    {
        get
        {
#if DEBUG
            if (Children.Count > 1)
                throw new InvalidOperationException($"{nameof(PageColumn)} takes one child; it has {Children.Count}.");
#endif
            return Children.Count > 0 ? Children[0] : null;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var child = Child;
        if (child is null) return new Size(0, 0);

        child.Measure(new Size(Math.Min(availableSize.Width, MaxContentWidth), availableSize.Height));
        // The child's own size, never the (possibly infinite) available width.
        return child.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(0, 0, Math.Min(finalSize.Width, MaxContentWidth), finalSize.Height));
        return finalSize;
    }
}
