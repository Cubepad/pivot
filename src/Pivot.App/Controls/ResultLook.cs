using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Scores;
using Pivot.Core.Teams;

namespace Pivot.App.Controls;

/// <summary>Paints a win or a loss like a performance score: a green or red tint, a clear edge and the text in the same colour.</summary>
internal static class ResultLook
{
    private static readonly Dictionary<Rgb, SolidColorBrush> Brushes = new();

    public static Border Badge() => new()
    {
        CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
        Child = new TextBlock
        {
            FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    public static void Paint(Border badge, string text, bool won, ElementTheme theme)
    {
        var look = ScoreColors.Result(won, theme != ElementTheme.Light);
        (badge.Background, badge.BorderBrush) = (Solid(look.Fill), Solid(look.Edge));
        if (badge.Child is TextBlock t) (t.Text, t.Foreground) = (text, Solid(look.Text));
    }

    private static SolidColorBrush Solid(Rgb c) => Brushes.TryGetValue(c, out var brush) ? brush
        : Brushes[c] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, c.R, c.G, c.B));
}

/// <summary>A team's streak, "W 5" or "L 3", as one badge. Anything else is plain text.</summary>
public sealed partial class StreakBadge : UserControl
{
    public static readonly DependencyProperty StreakProperty = DependencyProperty.Register(nameof(Streak),
        typeof(string), typeof(StreakBadge), new PropertyMetadata("", (d, _) => ((StreakBadge)d).Update()));

    private readonly Border _badge = ResultLook.Badge();

    public StreakBadge()
    {
        IsTabStop = false;
        (_badge.Height, _badge.MinWidth, _badge.Padding) = (22, 40, new Thickness(6, 0, 6, 0));
        Content = _badge;
        ActualThemeChanged += (_, _) => Update(); // the tints follow it
    }

    public string Streak { get => (string)GetValue(StreakProperty); set => SetValue(StreakProperty, value); }

    private void Update()
    {
        var streak = Streak ?? "";
        var known = streak.StartsWith('W') || streak.StartsWith('L');
        _badge.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
        if (!known) return;
        ResultLook.Paint(_badge, streak, streak.StartsWith('W'), ActualTheme);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, $"Streak: {streak}");
    }
}
