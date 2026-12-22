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
    private static readonly ScoreLook[] Looks = [ScoreColors.Result(false, false), ScoreColors.Result(true, false), ScoreColors.Result(false, true), ScoreColors.Result(true, true)];

    /// <summary>The three brushes of one look. Made per control, never shared app-wide: a shared brush keeps track of every
    /// element that ever used it, and slows down with each page opened.</summary>
    internal sealed record Brushes(SolidColorBrush Fill, SolidColorBrush Edge, SolidColorBrush Text);

    public static Brushes BrushesFor(bool won, ElementTheme theme)
    {
        var look = Looks[(theme != ElementTheme.Light ? 2 : 0) + (won ? 1 : 0)];
        return new(Solid(look.Fill), Solid(look.Edge), Solid(look.Text));
    }

    public static Border Badge() => new()
    {
        CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
        Child = new TextBlock
        {
            FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    public static void Paint(Border badge, string text, Brushes brushes)
    {
        (badge.Background, badge.BorderBrush) = (brushes.Fill, brushes.Edge);
        if (badge.Child is TextBlock t) (t.Text, t.Foreground) = (text, brushes.Text);
    }

    private static SolidColorBrush Solid(Rgb c) => new(Windows.UI.Color.FromArgb(255, c.R, c.G, c.B));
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
        ResultLook.Paint(_badge, streak, ResultLook.BrushesFor(streak.StartsWith('W'), ActualTheme));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, $"Streak: {streak}");
    }
}
