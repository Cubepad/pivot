using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Teams;
using Windows.UI;

namespace Pivot.App.Controls;

/// <summary>Home and away brushes for a game, chosen by <see cref="TeamColors.ForGame"/> against the theme's page background.</summary>
public static class TeamBrushes
{
    private static readonly Rgb LightBackground = Rgb.Parse("#FBFBFB");
    private static readonly Rgb DarkBackground = Rgb.Parse("#202020");

    public static (SolidColorBrush Home, SolidColorBrush Away) ForGame(int homeId, int awayId, string season, ElementTheme theme)
    {
        var background = theme == ElementTheme.Dark ? DarkBackground : LightBackground;
        var (home, away) = TeamColors.ForGame(homeId, awayId, season ?? "", background);
        return (new SolidColorBrush(ToColor(home)), new SolidColorBrush(ToColor(away)));
    }

    private static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);
}
