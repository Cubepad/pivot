namespace Pivot.Core.Teams;

/// <summary>One stop of a wash gradient: <see cref="Alpha"/> is the colour's opacity at <see cref="Offset"/> (0..1).</summary>
public readonly record struct WashStop(double Offset, Rgb Color, double Alpha);

/// <summary>
/// The colour wash behind Team and Game pages: stops for a gradient, with the opacity lowered where needed so body
/// text keeps at least 4.5:1 contrast against the blended page background.
/// </summary>
public static class TeamWash
{
    public static readonly Rgb DarkBackground = Rgb.Parse("#202020");
    public static readonly Rgb LightBackground = Rgb.Parse("#F3F3F3");
    static readonly Rgb DarkText = Rgb.Parse("#FFFFFF");
    static readonly Rgb LightText = Rgb.Parse("#000000");

    const double DarkMaxAlpha = 0.16;
    const double LightMaxAlpha = 0.10;
    const double MinTextContrast = 4.5;
    const double TeamFadeEnd = 0.6;
    const double GameFadeEnd = 0.45;

    /// <summary>Team page: the colour at the top-left, fading to transparent at 60% of the width.</summary>
    public static IReadOnlyList<WashStop> ForTeam(int teamId, string season, bool dark)
    {
        var colour = TeamColors.Visible(teamId, season, Background(dark));
        return [new(0, colour, Alpha(colour, dark)), new(TeamFadeEnd, colour, 0)];
    }

    /// <summary>Game page: away colour from the left edge, home colour from the right, each fading out by 45%.</summary>
    public static IReadOnlyList<WashStop> ForGame(int homeId, int awayId, string season, bool dark)
    {
        var (home, away) = TeamColors.ForGame(homeId, awayId, season, Background(dark));
        return
        [
            new(0, away, Alpha(away, dark)),
            new(GameFadeEnd, away, 0),
            new(1 - GameFadeEnd, home, 0),
            new(1, home, Alpha(home, dark)),
        ];
    }

    /// <summary>The theme's maximum opacity, lowered in steps of 0.01 until text contrast against the blend is at least 4.5.</summary>
    public static double Alpha(Rgb color, bool dark)
    {
        var background = Background(dark);
        var text = dark ? DarkText : LightText;
        var hundredths = (int)Math.Round((dark ? DarkMaxAlpha : LightMaxAlpha) * 100);
        for (; hundredths > 0; hundredths--)
            if (TeamColors.Contrast(text, Blend(color, hundredths / 100.0, background)) >= MinTextContrast) break;
        return hundredths / 100.0;
    }

    /// <summary><paramref name="over"/> drawn at <paramref name="alpha"/> on an opaque <paramref name="background"/>, per channel.</summary>
    public static Rgb Blend(Rgb over, double alpha, Rgb background) => new(
        Mix(over.R, background.R, alpha), Mix(over.G, background.G, alpha), Mix(over.B, background.B, alpha));

    static byte Mix(byte over, byte under, double alpha) =>
        (byte)Math.Clamp(Math.Round(over * alpha + under * (1 - alpha)), 0, 255);

    static Rgb Background(bool dark) => dark ? DarkBackground : LightBackground;
}
