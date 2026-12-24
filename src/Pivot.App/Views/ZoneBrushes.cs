using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.ViewModels;
using Windows.UI;

namespace Pivot.App.Views;

/// <summary>The standings zones in the accent colour: a strip beside the row and a faint tint behind it, weaker for the play-in.</summary>
public static class ZoneBrushes
{
    private static readonly Brush Transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    private static readonly SolidColorBrush PlayoffRow = new(Tint) { Opacity = 0.09 }, PlayInRow = new(Tint) { Opacity = 0.04 };

    /// <summary>These are copies of the accent colour, so they are given the new one when another is picked.</summary>
    static ZoneBrushes() => Accent.Repainted += () => PlayoffRow.Color = PlayInRow.Color = Tint;

    /// <summary>How strongly the accent-coloured strip shows.</summary>
    public static double Strip(StandingsZone zone) => zone switch
    {
        StandingsZone.Playoff => 1,
        StandingsZone.PlayIn => 0.45,
        _ => 0,
    };

    public static Brush Row(StandingsZone zone) => zone switch
    {
        StandingsZone.Playoff => PlayoffRow,
        StandingsZone.PlayIn => PlayInRow,
        _ => Transparent,
    };

    private static Color Tint => Application.Current.Resources.TryGetValue("SystemAccentColor", out var c) && c is Color accent
        ? accent
        : Color.FromArgb(255, 0, 120, 212);
}
