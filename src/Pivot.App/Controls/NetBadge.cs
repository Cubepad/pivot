using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.SeasonFeeds;

namespace Pivot.App.Controls;

/// <summary>A net rating or a difference of two, green above zero and red below it, like a win and a loss.</summary>
public sealed partial class NetBadge : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(NetBadge), new PropertyMetadata(double.NaN, (d, _) => ((NetBadge)d).Render()));

    private readonly Border _badge = ResultLook.Badge();

    public NetBadge()
    {
        IsTabStop = false;
        (_badge.MinWidth, _badge.Height, _badge.Padding) = (52, 24, new Thickness(6, 0, 6, 0));
        Content = _badge;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw); // the row says it
        ActualThemeChanged += (_, _) => Render();
        Loaded += (_, _) => Render();
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    private void Render()
    {
        if (!double.IsFinite(Value)) return;
        ResultLook.Paint(_badge, TeamLineups.Signed(Value), ResultLook.BrushesFor(Value >= 0, ActualTheme));
    }
}
