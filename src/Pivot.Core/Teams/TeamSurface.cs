namespace Pivot.Core.Teams;

/// <summary>One stop of a surface gradient: <see cref="Alpha"/> is the colour's opacity at <see cref="Offset"/> (0..1).</summary>
public readonly record struct WashStop(double Offset, Rgb Color, double Alpha);

/// <summary>
/// A team surface: gradient <paramref name="Stops"/> drawn under an acrylic layer tinted <paramref name="Tint"/> at
/// <paramref name="TintOpacity"/>, and the solid <paramref name="Fallbacks"/> shown instead when transparency is off
/// (one for a team; away then home for a game, each filling half the width).
/// </summary>
public sealed record SurfaceSpec(IReadOnlyList<WashStop> Stops, IReadOnlyList<Rgb> Fallbacks, Rgb Tint, double TintOpacity);

/// <summary>
/// The team-colour surface behind Team and Game pages. Colours sit under an acrylic tint of the theme's base colour;
/// their opacity is lowered where needed so body text keeps at least 4.5:1 contrast against the blended result.
/// </summary>
public static class TeamSurface
{
    public static readonly Rgb DarkBase = Rgb.Parse("#202020");
    public static readonly Rgb LightBase = Rgb.Parse("#F3F3F3");
    static readonly Rgb DarkText = Rgb.Parse("#FFFFFF");
    static readonly Rgb LightText = Rgb.Parse("#000000");

    public const double TintOpacity = 0.55;
    const double StartAlpha = 0.45;
    const double MinTextContrast = 4.5;
    const double TeamFadeEnd = 0.7;
    const double GameMiddle = 0.5;

    /// <summary>Team page: the team's colour from the top-left, fading to nothing at 70% of the diagonal.</summary>
    public static SurfaceSpec ForTeam(int teamId, string season, bool dark)
    {
        var colour = TeamColors.Visible(teamId, season, Base(dark));
        var alpha = EffectiveAlpha(colour, dark);
        return new([new(0, colour, alpha), new(TeamFadeEnd, colour, 0)], [Effective(colour, alpha, dark)],
            Base(dark), TintOpacity);
    }

    /// <summary>Game page: away colour from the left edge fading out by the middle, home colour rising to the right edge.</summary>
    public static SurfaceSpec ForGame(int homeId, int awayId, string season, bool dark)
    {
        var (home, away) = TeamColors.ForGame(homeId, awayId, season, Base(dark));
        var awayAlpha = EffectiveAlpha(away, dark);
        var homeAlpha = EffectiveAlpha(home, dark);
        return new(
            [new(0, away, awayAlpha), new(GameMiddle, away, 0), new(GameMiddle, home, 0), new(1, home, homeAlpha)],
            [Effective(away, awayAlpha, dark), Effective(home, homeAlpha, dark)],
            Base(dark), TintOpacity);
    }

    /// <summary>0.45, lowered in steps of 0.01 until body text contrast against the effective blend is at least 4.5.</summary>
    public static double EffectiveAlpha(Rgb colour, bool dark)
    {
        var text = dark ? DarkText : LightText;
        var hundredths = (int)Math.Round(StartAlpha * 100);
        for (; hundredths > 0; hundredths--)
            if (TeamColors.Contrast(text, Effective(colour, hundredths / 100.0, dark)) >= MinTextContrast) break;
        return hundredths / 100.0;
    }

    /// <summary>What the eye sees: the colour at <paramref name="alpha"/>, under the tint, on the theme's base.</summary>
    static Rgb Effective(Rgb colour, double alpha, bool dark) => Blend(colour, alpha * (1 - TintOpacity), Base(dark));

    /// <summary><paramref name="over"/> drawn at <paramref name="alpha"/> on an opaque <paramref name="background"/>, per channel.</summary>
    public static Rgb Blend(Rgb over, double alpha, Rgb background) => new(
        Mix(over.R, background.R, alpha), Mix(over.G, background.G, alpha), Mix(over.B, background.B, alpha));

    static byte Mix(byte over, byte under, double alpha) =>
        (byte)Math.Clamp(Math.Round(over * alpha + under * (1 - alpha)), 0, 255);

    static Rgb Base(bool dark) => dark ? DarkBase : LightBase;
}
