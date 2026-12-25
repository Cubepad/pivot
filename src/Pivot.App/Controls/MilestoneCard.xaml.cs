using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Players;

namespace Pivot.App.Controls;

/// <summary>A player about to reach a career milestone: who, how far off and the total so far. It opens the player.</summary>
public sealed partial class MilestoneCard : UserControl
{
    public static readonly DependencyProperty MilestoneProperty = DependencyProperty.Register(
        nameof(Milestone), typeof(Milestone), typeof(MilestoneCard), new PropertyMetadata(null, (d, _) => ((MilestoneCard)d).Render()));

    public MilestoneCard() => InitializeComponent();

    public Milestone? Milestone { get => (Milestone?)GetValue(MilestoneProperty); set => SetValue(MilestoneProperty, value); }

    private void Render()
    {
        if (Milestone is not { } m) return;
        Tile.SetTeam(m.TeamId, m.Season);
        (Photo.DisplayName, Photo.PlayerId) = (m.Name, m.PlayerId);
        (NameText.Text, LeftText.Text, DetailText.Text) = (m.Name, m.Text, m.Detail);
        AutomationProperties.SetName(Root, $"{m}, open player page");
    }

    private void Root_Click(object sender, RoutedEventArgs e)
    {
        if (Milestone is { } m) ((App)Application.Current).Services.GetRequiredService<Navigator>().Go("Player", m.PlayerId);
    }
}
