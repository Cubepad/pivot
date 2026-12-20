using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Pivot.App.Controls;

/// <summary>
/// One fixed colour per comparison slot, shared by the chart, chips, bars and leader text.
/// Light theme uses darker variants of the same hues so text in them is at least 4.5:1 on the light card.
/// </summary>
public static class PlayerColors
{
    private static readonly Color[] Dark =
    {
        Color.FromArgb(255, 0x4C, 0xC2, 0xFF),
        Color.FromArgb(255, 0xFF, 0x8C, 0x5A),
        Color.FromArgb(255, 0x8B, 0xD4, 0x6B),
        Color.FromArgb(255, 0xD9, 0x8B, 0xE8),
    };

    // Contrast on #FBFBFB: 5.89, 5.13, 4.95, 5.92.
    private static readonly Color[] Light =
    {
        Color.FromArgb(255, 0x00, 0x67, 0xA0),
        Color.FromArgb(255, 0xB5, 0x4A, 0x17),
        Color.FromArgb(255, 0x2E, 0x7D, 0x32),
        Color.FromArgb(255, 0x8E, 0x3F, 0xA8),
    };

    public static Color For(int index, ElementTheme theme)
    {
        var colors = theme == ElementTheme.Light ? Light : Dark;
        return colors[((index % colors.Length) + colors.Length) % colors.Length];
    }

    public static SolidColorBrush BrushFor(int index, ElementTheme theme) => new(For(index, theme));
}
