using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pivot.App.Controls;

/// <summary>
/// A rounded square in a team's colour, behind its logo or a player's photo. It is the only colour on a team's or player's
/// card, so a page full of them stays calm. With team colours off it is a neutral grey.
/// </summary>
public sealed partial class TeamTile : Grid
{
    public const double Corner = 10;

    /// <summary>The 76ers' logo is their own dark blue and red, so on a dark tile of either colour half of it disappears.</summary>
    private const int Sixers = 1610612755;

    /// <summary>The Jazz's logo is all dark purple. It stands on their light blue; a player's photo keeps the purple tile.</summary>
    private const int Jazz = 1610612762;
    private static readonly Windows.UI.Color JazzBlue = Windows.UI.Color.FromArgb(255, 0x6C, 0xAE, 0xDF);

    private int _teamId;
    private string _season = "";

    public TeamTile()
    {
        CornerRadius = new CornerRadius(Corner);
        ActualThemeChanged += (_, _) => Paint();
        Loaded += (_, _) => Paint(); // the theme may only be known now, and the Team colours setting may have changed
    }

    public void SetTeam(int teamId, string season)
    {
        (_teamId, _season) = (teamId, season);
        Paint();
    }

    private void Paint()
    {
        var light = ActualTheme == ElementTheme.Light;
        if (_teamId == Sixers && !light && TeamSurfaceLayer.Allowed)
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.White) { Opacity = 0.28 };
            return;
        }

        if (_teamId == Jazz && !light && TeamSurfaceLayer.Allowed && Children.Count > 0) // the logo is a child, a photo isn't
        {
            Background = new SolidColorBrush(JazzBlue) { Opacity = 0.42 };
            return;
        }

        var brush = _teamId > 0 && TeamSurfaceLayer.Allowed ? TeamBrushes.Visible(_teamId, _season, ActualTheme)
            : new SolidColorBrush(light ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White);
        brush.Opacity = _teamId > 0 && TeamSurfaceLayer.Allowed ? light ? 0.14 : 0.20 : 0.06;
        Background = brush;
    }
}
