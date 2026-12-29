using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Injuries;

namespace Pivot.App.Controls;

/// <summary>One line of an injury list. It opens the player, if Pivot knows them.</summary>
public sealed partial class InjuryRow : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(InjuryItem), typeof(InjuryRow), new PropertyMetadata(null, (d, _) => ((InjuryRow)d).Render()));

    public InjuryRow() => InitializeComponent();

    public InjuryItem? Item { get => (InjuryItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    private void Render()
    {
        if (Item is not { } i) return;
        (Photo.DisplayName, Photo.PlayerId, NameText.Text) = (i.Name, i.PlayerId, i.Name);
        Line.Show(i, i.Line);
        ToolTipService.SetToolTip(Root, i.Tip);
        Root.IsHitTestVisible = Root.IsTabStop = i.PlayerId > 0;
        AutomationProperties.SetName(Root, $"{i}. {i.Tip}");
    }

    private void Root_Click(object sender, RoutedEventArgs e)
    {
        if (Item is { PlayerId: > 0 } i) ((App)Application.Current).Services.GetRequiredService<Navigator>().Go("Player", i.PlayerId);
    }
}
