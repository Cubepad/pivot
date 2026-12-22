namespace Pivot.Core.Teams;

/// <summary>One stop of a surface gradient: <see cref="Alpha"/> is the colour's opacity at <see cref="Offset"/> (0..1).</summary>
public readonly record struct WashStop(double Offset, Rgb Color, double Alpha);

/// <summary>
/// A team surface: gradient <paramref name="Stops"/> under a tint of the theme's base colour <paramref name="Tint"/> at
/// <paramref name="TintOpacity"/>. A <paramref name="Diagonal"/> gradient runs from the top-left corner to the bottom-right,
/// otherwise it runs left to right.
/// </summary>
public sealed record SurfaceSpec(IReadOnlyList<WashStop> Stops, Rgb Tint, double TintOpacity, bool Diagonal);

/// <summary>
/// The team-colour surface behind Team and Game pages. Colours sit under a tint of the theme's base colour;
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

    /// <summary>Team page: the team's colour from the top-left, fading to nothing at 70% of the diagonal.</summary>
    public static SurfaceSpec ForTeam(int teamId, string season, bool dark)
    {
        var colour = TeamColors.Visible(teamId, season, Base(dark));
        var alpha = EffectiveAlpha(colour, dark);
        return new([new(0, colour, alpha), new(TeamFadeEnd, colour, 0)],
            Base(dark), TintOpacity, Diagonal: true);
    }

    /// <summary>How much of the colour is left at the far corner of a day on the team calendar.</summary>
    const double DayEnd = 0.6;

    /// <summary>A day on the team calendar: the opponent's colour over the whole card, easing off a little towards the bottom-right.</summary>
    public static SurfaceSpec ForDay(int teamId, string season, bool dark)
    {
        var colour = TeamColors.Visible(teamId, season, Base(dark));
        var alpha = EffectiveAlpha(colour, dark);
        return new([new(0, colour, alpha), new(1, colour, alpha * DayEnd)], Base(dark), TintOpacity, Diagonal: true);
    }

    /// <summary>Stops in a game surface: enough that the colour mix reads as one smooth sweep.</summary>
    public const int GameStops = 9;

    /// <summary>How far the opacity dips at the middle, as a fraction, so the two colours meet softly.</summary>
    const double GameMiddleDip = 0.3;

    /// <summary>
    /// Game page: the away colour at the left edge blending gradually into the home colour at the right edge. The colour
    /// moves evenly from one to the other across <see cref="GameStops"/> stops and the opacity dips a little in the middle,
    /// so the teams meet in a soft mix rather than a line. Every stop keeps body text readable.
    /// </summary>
    public static SurfaceSpec ForGame(int homeId, int awayId, string season, bool dark)
    {
        var (home, away) = TeamColors.ForGame(homeId, awayId, season, Base(dark));
        var awayAlpha = EffectiveAlpha(away, dark);
        var homeAlpha = EffectiveAlpha(home, dark);
        var stops = new WashStop[GameStops];
        for (var i = 0; i < GameStops; i++)
        {
            var t = i / (double)(GameStops - 1);
            var colour = Lerp(away, home, t);
            var alpha = (awayAlpha + (homeAlpha - awayAlpha) * t) * (1 - GameMiddleDip * Math.Sin(Math.PI * t));
            stops[i] = new(t, colour, Math.Min(alpha, EffectiveAlpha(colour, dark)));
        }
        return new(stops, Base(dark), TintOpacity, Diagonal: false);
    }

    static Rgb Lerp(Rgb a, Rgb b, double t) => new(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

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
