namespace Pivot.Core.Teams;

/// <summary>The solid colour of a team's band at the top of its box score card.</summary>
public static class TeamBand
{
    static readonly Rgb DarkText = Rgb.Parse("#FFFFFF");
    static readonly Rgb LightText = Rgb.Parse("#000000");

    const int StartHundredths = 30;
    const double MinTextContrast = 4.5;

    /// <summary>
    /// <paramref name="accent"/> blended onto the theme's base at 0.30, lowered in steps of 0.01 until the theme's body
    /// text (white in dark, black in light) has at least 4.5:1 contrast against the result.
    /// </summary>
    public static Rgb Fill(Rgb accent, bool dark)
    {
        var baseColour = dark ? TeamSurface.DarkBase : TeamSurface.LightBase;
        var text = dark ? DarkText : LightText;
        var fill = baseColour;
        for (var hundredths = StartHundredths; hundredths >= 0; hundredths--)
        {
            fill = TeamSurface.Blend(accent, hundredths / 100.0, baseColour);
            if (TeamColors.Contrast(text, fill) >= MinTextContrast) break;
        }
        return fill;
    }
}
