using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Scores;
using Pivot.Core.Teams;

namespace Pivot.App.Controls;

/// <summary>
/// A performance score on its colour (<see cref="ScoreColors"/>). A 10 gets a blue-to-purple blend; a 10+ deep purple with a
/// thin edge and, with <see cref="ShowLabel"/>, the word "Legendary". Without a score (NaN) it is a plain dash.
/// </summary>
public sealed partial class ScoreBadge : UserControl
{
    public static readonly DependencyProperty ScoreProperty = Register(nameof(Score), typeof(double), double.NaN);
    public static readonly DependencyProperty SizeProperty = Register(nameof(Size), typeof(double), 14.0);
    public static readonly DependencyProperty ShowLabelProperty = Register(nameof(ShowLabel), typeof(bool), false);

    private static DependencyProperty Register(string name, Type type, object fallback) =>
        DependencyProperty.Register(name, type, typeof(ScoreBadge), new PropertyMetadata(fallback, (d, _) => ((ScoreBadge)d).Update()));

    private static readonly Dictionary<Rgb, SolidColorBrush> Brushes = new();

    private readonly TextBlock _text = new()
    {
        Style = (Style)Application.Current.Resources["StatHeaderTextStyle"], // secondary, for the dash
        HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap,
    };
    private readonly TextBlock _label = new() { Text = "Legendary", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _box;

    public ScoreBadge()
    {
        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_text, Microsoft.UI.Xaml.FontNumeralAlignment.Tabular);
        _box = new Border { Child = _text, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(4) };
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _box, _label } };
        ActualThemeChanged += (_, _) => Update(); // the tints follow it
        Update();
    }

    /// <summary>The full score, which can pass 10; NaN for none.</summary>
    public double Score { get => (double)GetValue(ScoreProperty); set => SetValue(ScoreProperty, value); }

    /// <summary>The number's font size; the badge grows with it.</summary>
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>Writes "Legendary" beside a 10+, where there is room.</summary>
    public bool ShowLabel { get => (bool)GetValue(ShowLabelProperty); set => SetValue(ShowLabelProperty, value); }

    private void Update()
    {
        var none = double.IsNaN(Score);
        var tier = none ? ScoreTier.Normal : PerformanceScore.Tier(Score);
        _text.Text = PerformanceScore.Text(Score);
        _text.FontSize = Size;
        _text.FontWeight = none ? FontWeights.Normal : FontWeights.SemiBold;
        _box.Height = Math.Round(Size * 1.7);
        _box.MinWidth = Math.Round(Size * 2.9);
        _box.Padding = new Thickness(Math.Round(Size * 0.4), 0, Math.Round(Size * 0.4), 0);
        _box.BorderThickness = new Thickness(none ? 0 : 1);
        if (none)
        {
            _box.Background = null;
            _text.ClearValue(TextBlock.ForegroundProperty);
        }
        else if (tier == ScoreTier.Normal)
        {
            var look = ScoreColors.Look(Score, ActualTheme != ElementTheme.Light);
            (_box.Background, _box.BorderBrush, _text.Foreground) = (Solid(look.Fill), Solid(look.Edge), Solid(look.Text));
        }
        else
        {
            var legendary = tier == ScoreTier.Legendary;
            _box.Background = legendary ? Solid(ScoreColors.Legendary) : Blend();
            _box.BorderBrush = Solid(legendary ? ScoreColors.LegendaryEdge : ScoreColors.TenEdge);
            _text.Foreground = Solid(Rgb.Parse("FFFFFF"));
        }
        _label.Visibility = ShowLabel && tier == ScoreTier.Legendary ? Visibility.Visible : Visibility.Collapsed;
        _label.FontSize = Math.Max(12, Size * 0.6);
        _label.Foreground = Solid(ActualTheme == ElementTheme.Light ? ScoreColors.Legendary : Rgb.Parse("D9C8FF"));

        var spoken = PerformanceScore.Spoken(Score);
        AutomationProperties.SetName(this, spoken);
        ToolTipService.SetToolTip(this, none ? $"Players need {PerformanceScore.MinMinutes} minutes for a performance score" : null);
    }

    private static LinearGradientBrush Blend() => new()
    {
        StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1),
        GradientStops = { new GradientStop { Color = ToColor(ScoreColors.TenStart), Offset = 0 }, new GradientStop { Color = ToColor(ScoreColors.TenEnd), Offset = 1 } },
    };

    private static SolidColorBrush Solid(Rgb c) => Brushes.TryGetValue(c, out var brush) ? brush : Brushes[c] = new SolidColorBrush(ToColor(c));

    private static Windows.UI.Color ToColor(Rgb c) => Windows.UI.Color.FromArgb(255, c.R, c.G, c.B);
}
