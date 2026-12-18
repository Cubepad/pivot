using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Pivot.App.Controls;

/// <summary>One fixed colour per comparison slot, shared by the chart, chips and bars.</summary>
public static class PlayerColors
{
    private static readonly Color[] Colors =
    {
        Color.FromArgb(255, 0x4C, 0xC2, 0xFF),
        Color.FromArgb(255, 0xFF, 0x8C, 0x5A),
        Color.FromArgb(255, 0x8B, 0xD4, 0x6B),
        Color.FromArgb(255, 0xD9, 0x8B, 0xE8),
    };

    public static Color For(int index) => Colors[((index % Colors.Length) + Colors.Length) % Colors.Length];

    public static SolidColorBrush BrushFor(int index) => new(For(index));
}
