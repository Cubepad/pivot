using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pivot.App.Controls;

/// <summary>
/// The thin bar a long page keeps at its top once its header and tabs have scrolled out of sight. It lies over the page, so nothing
/// moves when it comes or goes, and its tabs and the page's always have the same one selected.
/// </summary>
internal sealed class SlimHeader
{
    private const double PageTop = 24; // the page's padding above the scroller, which the bar covers too

    private readonly ScrollViewer _scroll;
    private readonly FrameworkElement _header, _bar;
    private readonly SelectorBar _tabs, _barTabs;

    /// <param name="content">What the scroller holds.</param>
    /// <param name="header">The page's header; the bar waits for it alone while there are no tabs.</param>
    public SlimHeader(ScrollViewer scroll, FrameworkElement content, FrameworkElement header, SelectorBar tabs, FrameworkElement bar, SelectorBar barTabs)
    {
        (_scroll, _header, _tabs, _bar, _barTabs) = (scroll, header, tabs, bar, barTabs);
        bar.Visibility = Visibility.Collapsed;
        foreach (var tab in tabs.Items) barTabs.Items.Add(new SelectorBarItem { Text = tab.Text });
        tabs.SelectionChanged += (_, _) => Follow(tabs, barTabs);
        barTabs.SelectionChanged += (_, _) => Follow(barTabs, tabs);
        Follow(tabs, barTabs);
        scroll.ViewChanged += (_, _) => Update();
        header.SizeChanged += (_, _) => Update();
        // What is brought into view, by the Tab key say, must not end up under the bar.
        content.BringIntoViewRequested += (_, e) =>
        {
            var r = e.TargetRect;
            e.TargetRect = new Windows.Foundation.Rect(r.X, r.Y - Covered, r.Width, r.Height + Covered);
        };
    }

    public bool IsShown => _bar.Visibility == Visibility.Visible;

    /// <summary>How much of the scroller lies under the bar.</summary>
    private double Covered => _bar.Height - PageTop;

    private static void Follow(SelectorBar from, SelectorBar to)
    {
        if (from.SelectedItem is { } item && from.Items.IndexOf(item) is >= 0 and var i && i < to.Items.Count && to.SelectedItem != to.Items[i]) to.SelectedItem = to.Items[i];
    }

    /// <summary>Shows the bar once it covers the last of the header. Called on every scroll, and by the page when its tabs come or go.</summary>
    public void Update()
    {
        for (var i = 0; i < _tabs.Items.Count; i++) _barTabs.Items[i].Visibility = _tabs.Items[i].Visibility;
        _barTabs.Visibility = _tabs.Visibility;
        var show = _scroll.VerticalOffset > 0 && Bottom() <= Covered;
        if (show == IsShown) return;
        if (show)
        {
            _bar.Visibility = Visibility.Visible;
            Motion.Fade(_bar, 120);
            return;
        }
        var focused = _bar.XamlRoot is { } root && Within(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) as DependencyObject);
        _bar.Visibility = Visibility.Collapsed;
        if (focused) _tabs.Focus(FocusState.Programmatic);
    }

    /// <summary>For another tab: with the bar showing, its content starts right under it.</summary>
    public void ToContent()
    {
        if (IsShown) _scroll.ChangeView(null, Math.Ceiling(_scroll.VerticalOffset + Bottom() - Covered), null, disableAnimation: true);
    }

    /// <summary>Where the header, tabs included, ends in the scroller.</summary>
    private double Bottom()
    {
        var last = _tabs.Visibility == Visibility.Visible ? _tabs : _header;
        return last.TransformToVisual(_scroll).TransformPoint(new Windows.Foundation.Point(0, last.ActualHeight)).Y;
    }

    private bool Within(DependencyObject? element)
    {
        for (; element is not null; element = VisualTreeHelper.GetParent(element))
            if (element == _bar) return true;
        return false;
    }
}
