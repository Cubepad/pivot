using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.ViewModels;
using Windows.UI;

namespace Pivot.App.Views;

/// <summary>Row tints for the standings zones: playoff spots stronger, play-in spots fainter, both in the accent colour.</summary>
public static class ZoneBrushes
{
    private static readonly Brush Transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    private static Brush? _playoff;
    private static Brush? _playIn;

    public static Brush For(StandingsZone zone) => zone switch
    {
        StandingsZone.Playoff => _playoff ??= Accent(0.22),
        StandingsZone.PlayIn => _playIn ??= Accent(0.09),
        _ => Transparent,
    };

    private static Brush Accent(double opacity)
    {
        var color = Application.Current.Resources.TryGetValue("SystemAccentColor", out var c) && c is Color accent
            ? accent
            : Color.FromArgb(255, 0, 120, 212);
        return new SolidColorBrush(color) { Opacity = opacity };
    }
}
