using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// What a team's card is drawn on: its colours (<see cref="TeamSurfaceLayer"/>, empty when team colours are off) and a large,
/// faint logo running off the right edge. For a <see cref="Card.Surface"/>; it never makes the card bigger.
/// </summary>
public sealed partial class CardBackdrop : Grid
{
    private readonly TeamSurfaceLayer _colours = new() { Radius = 7 };
    private readonly TeamLogo _logo = new() { IsHitTestVisible = false };
    private readonly Canvas _room = new() { IsHitTestVisible = false }; // asks for no space of its own

    public CardBackdrop()
    {
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_logo, AccessibilityView.Raw);
        Children.Add(_colours);
        _room.Children.Add(_logo);
        Children.Add(_room);
        SizeChanged += (_, e) => Place(e.NewSize);
        ActualThemeChanged += (_, _) => Fade();
        Loaded += (_, _) => Fade();
    }

    /// <summary>The faint logo's size.</summary>
    public double LogoSize { get; set; } = 168;

    public void SetTeam(int teamId, string season, string abbreviation)
    {
        _logo.Visibility = teamId > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (teamId <= 0) { _colours.Clear(); return; }
        _colours.SetTeam(teamId, season);
        (_logo.Size, _logo.Abbreviation, _logo.Season, _logo.TeamId) = (LogoSize, abbreviation, season, teamId);
    }

    private void Fade() => _logo.Opacity = ActualTheme == ElementTheme.Light ? 0.10 : 0.13;

    private void Place(Size size)
    {
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, size.Width, size.Height) };
        Canvas.SetLeft(_logo, size.Width - LogoSize * 0.82);
        Canvas.SetTop(_logo, (size.Height - LogoSize) / 2);
    }
}
