using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Stats;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>
/// One player's game as a card: a saved performance, or a favourite player's latest game. It opens the game, the name opens
/// the player, and the bookmark saves the performance.
/// </summary>
public sealed partial class PerformanceCard : UserControl
{
    public static readonly DependencyProperty PerformanceProperty = DependencyProperty.Register(
        nameof(Performance), typeof(SavedPerformance), typeof(PerformanceCard), new PropertyMetadata(null, (d, _) => ((PerformanceCard)d).Render()));

    public PerformanceCard() => InitializeComponent();

    public SavedPerformance? Performance { get => (SavedPerformance?)GetValue(PerformanceProperty); set => SetValue(PerformanceProperty, value); }

    private void Render()
    {
        if (Performance is not { } p) return;
        Tile.SetTeam(p.TeamId, p.Season);
        Photo.DisplayName = p.Name;
        Photo.PlayerId = p.PlayerId;
        NameText.Text = p.Name;
        var thisYear = $" {DateTime.Today.Year}"; // left out: the line is short of room
        var date = p.DateText.EndsWith(thisYear, StringComparison.Ordinal) ? p.DateText[..^thisYear.Length] : p.DateText;
        GameLine.Text = $"{p.TeamAbbr} {p.GameText} \u00b7 {date}";
        Badge.Score = p.Score ?? double.NaN;
        Pts.Text = p.Pts.ToString(CultureInfo.CurrentCulture);
        Reb.Text = StatFormat.Count(p.Reb);
        Ast.Text = StatFormat.Count(p.Ast);
        Shooting.Text = p.ShootingText;
        Other.Text = p.OtherText;
        Save.Subject = $"{p.Name}'s performance";
        Save.PlayerId = p.PlayerId;
        Save.GameId = p.GameId;
        (Share.PlayerId, Share.GameId) = (p.PlayerId, p.GameId);
        ToolTipService.SetToolTip(Root, "Open game");
        AutomationProperties.SetName(Root, $"{p}, open game");
    }

    /// <summary>"Legendary" fits beside the numbers only on a wider card; the purple 10+ says it on the others.</summary>
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) => Badge.ShowLabel = e.NewSize.Width >= 430;

    private static void Go(string tag, object parameter) =>
        ((App)Application.Current).Services.GetRequiredService<Navigator>().Go(tag, parameter);

    private void Root_Click(object sender, RoutedEventArgs e)
    {
        if (Performance is { } p) Go("Game", p.GameId);
    }

    private void Player_Click(object sender, RoutedEventArgs e)
    {
        if (Performance is { } p) Go("Player", p.PlayerId);
    }
}
