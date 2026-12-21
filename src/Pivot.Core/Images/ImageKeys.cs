using System.Globalization;

namespace Pivot.Core.Images;

public enum ImageKind { Team, Player }

public readonly record struct ImageKey(ImageKind Kind, int Id);

/// <summary>Image keys and the CDN URLs behind them.</summary>
public static class ImageKeys
{
    private const int SeattleTeamId = 1610612760;
    private const int FirstOklahomaCityStartYear = 2008;

    /// <summary>The team's logo key; null for Seattle seasons (before 2008-09), which show the SEA badge instead.</summary>
    public static ImageKey? Logo(int teamId, string season)
    {
        if (teamId == SeattleTeamId)
        {
            // An unusable season can't be shown as the Thunder, so Seattle's badge stands in.
            if (season is not { Length: >= 4 }
                || !int.TryParse(season.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var startYear)
                || startYear < FirstOklahomaCityStartYear)
                return null;
        }
        return new ImageKey(ImageKind.Team, teamId);
    }

    public static ImageKey Headshot(int playerId) => new(ImageKind.Player, playerId);

    public static Uri UrlFor(ImageKey key) => key.Kind switch
    {
        ImageKind.Team => new Uri($"https://cdn.nba.com/logos/nba/{key.Id}/primary/L/logo.svg"),
        _ => new Uri($"https://cdn.nba.com/headshots/nba/latest/260x190/{key.Id}.png"),
    };
}
