using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Teams;
using Windows.UI;

namespace Pivot.App.Controls;

/// <summary>Team brushes chosen by <see cref="TeamColors"/> against the theme's page background.</summary>
public static class TeamBrushes
{
    private static readonly Rgb LightBackground = Rgb.Parse("#FBFBFB");
    private static readonly Rgb DarkBackground = Rgb.Parse("#202020");

    /// <summary>Home and away brushes for a game, from <see cref="TeamColors.ForGame"/>.</summary>
    public static (SolidColorBrush Home, SolidColorBrush Away) ForGame(int homeId, int awayId, string season, ElementTheme theme)
    {
        var (home, away) = TeamColors.ForGame(homeId, awayId, season ?? "", Background(theme));
        return (new SolidColorBrush(ToColor(home)), new SolidColorBrush(ToColor(away)));
    }

    /// <summary>Home and away colours for a game as <see cref="Rgb"/>, for callers that blend them further (see <see cref="TeamBand"/>).</summary>
    public static (Rgb Home, Rgb Away) ColorsForGame(int homeId, int awayId, string season, ElementTheme theme) =>
        TeamColors.ForGame(homeId, awayId, season ?? "", Background(theme));

    /// <summary>One team's accent: its primary, or its secondary when the primary is too faint (<see cref="TeamColors.Visible"/>).</summary>
    public static SolidColorBrush Visible(int teamId, string season, ElementTheme theme) =>
        new(ToColor(TeamColors.Visible(teamId, season ?? "", Background(theme))));

    /// <summary>A brush for each compared player or team, all told apart, from <see cref="CompareColors"/>.</summary>
    public static IReadOnlyList<Brush> ForCompare(IEnumerable<(int TeamId, string Season)> teams, ElementTheme theme) =>
        CompareColors.For(teams.ToList(), theme != ElementTheme.Light).Select(c => (Brush)new SolidColorBrush(ToColor(c))).ToList();

    private static Rgb Background(ElementTheme theme) => theme == ElementTheme.Dark ? DarkBackground : LightBackground;

    private static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);
}
