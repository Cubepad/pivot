using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pivot.App;

/// <summary>
/// Remembers a page's vertical scroll offset for <see cref="IPageState"/> and puts it back once the content has been laid out.
/// <see cref="Request"/> stores the offset; <see cref="TryApply"/> applies it (without animation, clamped to what the content
/// allows) as soon as the scroller has a layout, and keeps it for the next try until then. The page calls it when its data has
/// rendered: on Loaded, and after each asynchronous load.
/// </summary>
internal sealed class ScrollRestore(Func<ScrollViewer?> find)
{
    private double? _pending;

    /// <summary>The scroller's real position (0 before it has one).</summary>
    public double Offset => find()?.VerticalOffset ?? 0;

    /// <summary>Drops a restore that is still waiting: the user changed the page's choices, so the old offset no longer fits.</summary>
    public void Cancel() => _pending = null;

    /// <summary>Asks for this offset to be applied by the next successful <see cref="TryApply"/>. 0 counts too: a page kept between visits is still where it was left.</summary>
    public void Request(double offset) => _pending = offset;

    /// <summary>True when nothing is waiting (it was applied now or before); false while the scroller has no layout yet.</summary>
    public bool TryApply()
    {
        if (_pending is not { } offset) return true;
        if (find() is not { } scroll || scroll.XamlRoot == null) return false;
        scroll.UpdateLayout();
        if (scroll.ViewportHeight <= 0 || scroll.ExtentHeight <= 0) return false; // not measured yet
        scroll.ChangeView(null, Math.Min(offset, scroll.ScrollableHeight), null, disableAnimation: true);
        _pending = null;
        return true;
    }

    /// <summary>The first ScrollViewer inside <paramref name="root"/> (a ListView's own), or null before its template is applied.</summary>
    public static ScrollViewer? Inside(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer scroll) return scroll;
            if (Inside(child) is { } found) return found;
        }
        return null;
    }
}
