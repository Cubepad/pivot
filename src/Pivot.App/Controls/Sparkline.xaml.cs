using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Pivot.Core.Charts;
using Pivot.Core.Games;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// A tiny game-flow shape: margin (home − away) filled above zero in the home colour and below in the away colour.
/// No axes, no line. Null points show a faint flat line as a placeholder.
/// </summary>
public sealed partial class Sparkline : UserControl
{
    private const double FillOpacity = 0.7;

    public static readonly DependencyProperty PointsProperty = Register(nameof(Points), typeof(IReadOnlyList<SparkPoint>), null);
    public static readonly DependencyProperty HomeTeamIdProperty = Register(nameof(HomeTeamId), typeof(int), 0);
    public static readonly DependencyProperty AwayTeamIdProperty = Register(nameof(AwayTeamId), typeof(int), 0);
    public static readonly DependencyProperty SeasonProperty = Register(nameof(Season), typeof(string), "");
    public static readonly DependencyProperty HomeAbbrProperty = Register(nameof(HomeAbbr), typeof(string), "Home");
    public static readonly DependencyProperty AwayAbbrProperty = Register(nameof(AwayAbbr), typeof(string), "Away");

    private static DependencyProperty Register(string name, Type type, object? fallback) =>
        DependencyProperty.Register(name, type, typeof(Sparkline),
            new PropertyMetadata(fallback, (d, _) => ((Sparkline)d).Redraw()));

    public Sparkline()
    {
        InitializeComponent();
        // Enqueue so the ThemeResource probe has picked up the new theme before we read it.
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(Redraw);
        AutomationProperties.SetName(this, "Game flow not loaded");
    }

    /// <summary>Samples with X in 0..1 across the game, from <see cref="GameAnalysis.Sparkline"/>.</summary>
    public IReadOnlyList<SparkPoint>? Points
    {
        get => (IReadOnlyList<SparkPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public int HomeTeamId { get => (int)GetValue(HomeTeamIdProperty); set => SetValue(HomeTeamIdProperty, value); }
    public int AwayTeamId { get => (int)GetValue(AwayTeamIdProperty); set => SetValue(AwayTeamIdProperty, value); }
    public string Season { get => (string)GetValue(SeasonProperty); set => SetValue(SeasonProperty, value); }

    /// <summary>Team abbreviations, used only for the accessible name.</summary>
    public string HomeAbbr { get => (string)GetValue(HomeAbbrProperty); set => SetValue(HomeAbbrProperty, value); }
    public string AwayAbbr { get => (string)GetValue(AwayAbbrProperty); set => SetValue(AwayAbbrProperty, value); }

    private void Plot_SizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        Plot.Children.Clear();
        var w = Plot.ActualWidth;
        var h = Plot.ActualHeight;
        var mid = h / 2;
        var points = Points;

        if (points is null || points.Count == 0)
        {
            AutomationProperties.SetName(this, "Game flow not loaded");
            if (w <= 0 || h <= 0) return;
            var gridBrush = GridProbe.Background ?? new SolidColorBrush(Microsoft.UI.Colors.DimGray);
            Plot.Children.Add(new Line { X1 = 0, Y1 = mid, X2 = w, Y2 = mid, Stroke = gridBrush, StrokeThickness = 1 });
            return;
        }

        var final = (int)Math.Round(points[^1].Margin);
        AutomationProperties.SetName(this, final == 0
            ? "Final margin tied"
            : $"Final margin {(final > 0 ? HomeAbbr : AwayAbbr)} by {Math.Abs(final)}");
        if (w <= 0 || h <= 0) return;

        var (homeBrush, awayBrush) = TeamBrushes.ForGame(HomeTeamId, AwayTeamId, Season, ActualTheme);
        var scale = FlowLayout.Scale(points.Select(p => p.Margin));

        // Step shape: each sample's margin holds from the previous sample's X to its own (the first from 0).
        var steps = new List<Point>(points.Count * 2);
        var prevX = 0.0;
        foreach (var p in points)
        {
            var x = Math.Clamp(p.X, 0, 1) * w;
            var y = mid - p.Margin / scale * mid;
            steps.Add(new Point(prevX, y));
            steps.Add(new Point(x, y));
            prevX = x;
        }

        Plot.Children.Add(Fill(steps, mid, above: true, homeBrush));
        Plot.Children.Add(Fill(steps, mid, above: false, awayBrush));
    }

    /// <summary>The step shape clamped to the middle line on the other side: exact for a step line.</summary>
    private static Polygon Fill(List<Point> steps, double mid, bool above, Brush brush)
    {
        var poly = new Polygon { Fill = brush, Opacity = FillOpacity, IsHitTestVisible = false };
        poly.Points.Add(new Point(steps[0].X, mid));
        foreach (var s in steps)
            poly.Points.Add(new Point(s.X, above ? Math.Min(s.Y, mid) : Math.Max(s.Y, mid)));
        poly.Points.Add(new Point(steps[^1].X, mid));
        return poly;
    }
}
