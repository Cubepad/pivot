using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>A season's champion on the Playoffs page: the team, who it beat, and the best player of the Finals.</summary>
public sealed partial class ChampionCard : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(ChampionRow), typeof(ChampionCard), new PropertyMetadata(null, (d, _) => ((ChampionCard)d).Render()));

    public ChampionCard() => InitializeComponent();

    public ChampionRow? Item { get => (ChampionRow?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    public event RoutedEventHandler? Click;

    private void Render()
    {
        if (Item is not { } c) return;
        Tile.SetTeam(c.Winner.TeamId, c.Season);
        (Logo.Abbreviation, Logo.Season, Logo.TeamId) = (c.Winner.Abbr, c.Season, c.Winner.TeamId);
        SeasonText.Text = c.SeasonText;
        NameText.Text = c.Winner.Name;
        BeatText.Text = $"Beat the {c.Loser.Name} {c.Score}";
        BestPanel.Visibility = c.Best is null ? Visibility.Collapsed : Visibility.Visible;
        if (c.Best is { } best)
        {
            Badge.Score = best.Score ?? double.NaN;
            Badge.Visibility = best.Score is null ? Visibility.Collapsed : Visibility.Visible;
            BestPanel.ColumnSpacing = best.Score is null ? 0 : 8;
            BestText.Text = best.Score is null ? $"Finals top scorer: {best.Name}, {best.Pts:0.0}" : $"Finals best: {best.Name}";
            ToolTipService.SetToolTip(BestPanel, $"{best.Name} ({best.TeamAbbr}) averaged {best.Pts:0.0} points" +
                (best.Reb is { } reb ? $", {reb:0.0} rebounds" : "") + (best.Ast is { } ast ? $", {ast:0.0} assists" : ""));
        }
        AutomationProperties.SetName(Root, $"{c.Season}: {c.Winner.Name} beat the {c.Loser.Name} {c.Score}" + (c.Best is { } b ? $", {(b.Score is null ? "top scorer" : "best")} in the Finals {b.Name}" : "") + ", open this bracket");
    }

    private void Root_Click(object sender, RoutedEventArgs e) => Click?.Invoke(this, e);
}
