using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>
/// One player's game as a card: a saved performance, or a favourite player's latest game. It opens the game, the name opens
/// the player, and the bookmark saves the performance. <see cref="ShowStar"/> adds a star that raises <see cref="StarClick"/>.
/// </summary>
public sealed partial class PerformanceCard : UserControl
{
    public static readonly DependencyProperty PerformanceProperty = DependencyProperty.Register(
        nameof(Performance), typeof(SavedPerformance), typeof(PerformanceCard), new PropertyMetadata(null, (d, _) => ((PerformanceCard)d).Render()));

    public static readonly DependencyProperty ShowStarProperty = DependencyProperty.Register(
        nameof(ShowStar), typeof(bool), typeof(PerformanceCard), new PropertyMetadata(false, (d, _) => ((PerformanceCard)d).Render()));

    public static readonly DependencyProperty FeaturedProperty = DependencyProperty.Register(
        nameof(Featured), typeof(bool), typeof(PerformanceCard), new PropertyMetadata(false, (d, _) => ((PerformanceCard)d).Feature()));

    public PerformanceCard()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => Render(); // the accent bar is theme-specific
    }

    public SavedPerformance? Performance { get => (SavedPerformance?)GetValue(PerformanceProperty); set => SetValue(PerformanceProperty, value); }

    public bool ShowStar { get => (bool)GetValue(ShowStarProperty); set => SetValue(ShowStarProperty, value); }

    /// <summary>The Saved page's look: the photo stands on a tile of the team's colour, in place of the strip at the left.</summary>
    public bool Featured { get => (bool)GetValue(FeaturedProperty); set => SetValue(FeaturedProperty, value); }

    public event RoutedEventHandler? StarClick;

    private void Feature()
    {
        Accent.Visibility = Featured ? Visibility.Collapsed : Visibility.Visible;
        Body.Margin = new Thickness(Featured ? -Body.ColumnSpacing : 0, 0, 0, 0); // the empty strip's column keeps its spacing
        Tile.Visibility = Featured ? Visibility.Visible : Visibility.Collapsed;
        (Photo.Size, Photo.IsCutout) = Featured ? (76, true) : (48, false);
        NameText.FontSize = Featured ? 16 : 14;
        // Low enough to run under the buttons in the corner, so a long name fits.
        Who.VerticalAlignment = Featured ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        Who.Margin = new Thickness(0, 0, 0, Featured ? 4 : 0);
        Grid.SetColumnSpan(Who, Featured ? 2 : 1);
        Render();
    }

    private void Render()
    {
        if (Performance is not { } p) return;
        var played = p.GameId.Length > 0;
        var whenPlayed = played ? Visibility.Visible : Visibility.Collapsed;
        Accent.Background = TeamBrushes.Visible(p.TeamId, p.Season, ActualTheme);
        if (Featured) Tile.SetTeam(p.TeamId, p.Season);
        Photo.DisplayName = p.Name;
        Photo.PlayerId = p.PlayerId;
        NameText.Text = p.Name;
        var thisYear = $" {DateTime.Today.Year}"; // left out: the line is short of room
        var date = p.DateText.EndsWith(thisYear, StringComparison.Ordinal) ? p.DateText[..^thisYear.Length] : p.DateText;
        GameLine.Text = played ? $"{p.TeamAbbr} {p.GameText} \u00b7 {date}" : p.GameText;
        Badge.Score = p.Score ?? double.NaN;
        Pts.Text = p.Pts.ToString(CultureInfo.CurrentCulture);
        Reb.Text = p.Reb.ToString(CultureInfo.CurrentCulture);
        Ast.Text = p.Ast.ToString(CultureInfo.CurrentCulture);
        Shooting.Text = p.ShootingText;
        Other.Text = p.OtherText;
        Numbers.Visibility = Details.Visibility = Save.Visibility = whenPlayed;
        Save.Subject = $"{p.Name}'s performance";
        Save.PlayerId = p.PlayerId;
        Save.GameId = p.GameId;
        Star.Visibility = ShowStar ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(Star, $"Remove {p.Name} from favourites");
        ToolTipService.SetToolTip(Root, played ? "Open game" : "Open player page");
        AutomationProperties.SetName(Root, played ? $"{p}, open game" : $"{p}, open player page");
    }

    private static void Go(string tag, object parameter) =>
        ((App)Application.Current).Services.GetRequiredService<Navigator>().Go(tag, parameter);

    private void Root_Click(object sender, RoutedEventArgs e)
    {
        if (Performance is not { } p) return;
        if (p.GameId.Length > 0) Go("Game", p.GameId);
        else Go("Player", p.PlayerId);
    }

    private void Player_Click(object sender, RoutedEventArgs e)
    {
        if (Performance is { } p) Go("Player", p.PlayerId);
    }

    private void Star_Click(object sender, RoutedEventArgs e) => StarClick?.Invoke(this, e);
}
