using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Injuries;

namespace Pivot.App.Controls;

/// <summary>"● Out · foot · about 11 Jan", with the whole of it as a tooltip. Hidden for a healthy player.</summary>
public sealed partial class InjuryLine : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(InjuryItem), typeof(InjuryLine), new PropertyMetadata(null, (d, e) => ((InjuryLine)d).Show(e.NewValue as InjuryItem)));

    public InjuryLine() => InitializeComponent();

    /// <summary>For a template; code calls <see cref="Show"/>.</summary>
    public InjuryItem? Item { get => (InjuryItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    /// <param name="text">What to show; the injury's own text without it.</param>
    public void Show(InjuryItem? injury, string? text = null)
    {
        Visibility = injury is null ? Visibility.Collapsed : Visibility.Visible;
        if (injury is null) return;
        Label.Text = text ?? injury.Text;
        OutDot.Visibility = injury.IsOut ? Visibility.Visible : Visibility.Collapsed;
        DayDot.Visibility = injury.IsOut ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(this, injury.Tip);
    }
}
