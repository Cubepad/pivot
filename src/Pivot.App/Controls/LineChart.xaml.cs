using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Pivot.Core.Charts;
using Pivot.Core.Compare;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>Up to four player lines on shared axes. Geometry comes from <see cref="ChartLayout"/>.</summary>
public sealed partial class LineChart : UserControl
{
    private const double MarginLeft = 44, MarginBottom = 32, MarginRight = 12, DotRadius = 4;

    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series), typeof(IReadOnlyList<Series>), typeof(LineChart),
        new PropertyMetadata(null, (d, _) => ((LineChart)d).Redraw()));

    public static readonly DependencyProperty XTitleProperty = DependencyProperty.Register(
        nameof(XTitle), typeof(string), typeof(LineChart),
        new PropertyMetadata("", (d, _) => ((LineChart)d).Redraw()));

    public static readonly DependencyProperty YTitleProperty = DependencyProperty.Register(
        nameof(YTitle), typeof(string), typeof(LineChart),
        new PropertyMetadata("", (d, _) => ((LineChart)d).Redraw()));

    /// <summary>The names above the lines; needless when there is only one and the page says whose it is.</summary>
    public bool ShowLegend
    {
        get => LegendPanel.Visibility == Visibility.Visible;
        set => LegendPanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A colour per series, in the same order.</summary>
    public IReadOnlyList<Brush>? Colors
    {
        get => _colors;
        set { _colors = value; Redraw(); }
    }

    private IReadOnlyList<Brush>? _colors;

    private Brush ColorOf(int i) => _colors is { } c && i < c.Count ? c[i] : TextProbe.Background ?? new SolidColorBrush(Microsoft.UI.Colors.Gray);

    public LineChart()
    {
        InitializeComponent();
        // Enqueue so the ThemeResource probes have picked up the new theme before we read them.
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(Redraw);
    }

    public IReadOnlyList<Series>? Series
    {
        get => (IReadOnlyList<Series>?)GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    public string XTitle
    {
        get => (string)GetValue(XTitleProperty);
        set => SetValue(XTitleProperty, value);
    }

    public string YTitle
    {
        get => (string)GetValue(YTitleProperty);
        set => SetValue(YTitleProperty, value);
    }

    private void Plot_SizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    /// <summary>Room for half a tick label, or for the y title on its own line above the top tick.</summary>
    private double MarginTop => string.IsNullOrEmpty(YTitle) ? 12 : 30;

    private void Redraw()
    {
        Plot.Children.Clear();
        LegendPanel.Children.Clear();

        var series = Series;
        if (series is null || series.Count == 0) return;
        var all = series.SelectMany(s => s.Points).ToList();
        if (all.Count == 0) return;

        var textBrush = TextProbe.Background ?? new SolidColorBrush(Microsoft.UI.Colors.Gray);
        var gridBrush = GridProbe.Background ?? new SolidColorBrush(Microsoft.UI.Colors.DimGray);

        for (var i = 0; i < series.Count; i++)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            item.Children.Add(new Ellipse
            {
                Width = 10, Height = 10, Fill = ColorOf(i), VerticalAlignment = VerticalAlignment.Center,
            });
            item.Children.Add(new TextBlock { Text = series[i].Name, VerticalAlignment = VerticalAlignment.Center });
            LegendPanel.Children.Add(item);
        }

        var plotW = Plot.ActualWidth - MarginLeft - MarginRight;
        var plotH = Plot.ActualHeight - MarginTop - MarginBottom;
        if (plotW <= 0 || plotH <= 0) return;

        var wholeX = all.All(p => p.X == Math.Floor(p.X));
        var (xMin, xMax, xTicks) = ChartLayout.NiceAxis(all.Min(p => p.X), all.Max(p => p.X), 8, wholeX ? 1 : 0);
        var (yMin, yMax, yTicks) = ChartLayout.NiceAxis(all.Min(p => p.Y), all.Max(p => p.Y), 5);

        foreach (var t in yTicks)
        {
            var y = MarginTop + ChartLayout.ToPixels(new[] { (xMin, t) }, xMin, xMax, yMin, yMax, plotW, plotH)[0].Y;
            Plot.Children.Add(Line(MarginLeft, y, MarginLeft + plotW, y, gridBrush));
            var label = Label(Format(t), textBrush);
            Canvas.SetLeft(label, 0);
            Canvas.SetTop(label, y - 9);
            label.Width = MarginLeft - 6;
            label.TextAlignment = TextAlignment.Right;
            Plot.Children.Add(label);
        }

        foreach (var t in xTicks)
        {
            var x = MarginLeft + ChartLayout.ToPixels(new[] { (t, yMin) }, xMin, xMax, yMin, yMax, plotW, plotH)[0].X;
            Plot.Children.Add(Line(x, MarginTop, x, MarginTop + plotH, gridBrush));
            var label = Label(Format(t), textBrush);
            Canvas.SetLeft(label, x - 20);
            Canvas.SetTop(label, MarginTop + plotH + 4);
            label.Width = 40;
            label.TextAlignment = TextAlignment.Center;
            Plot.Children.Add(label);
        }

        var xTitle = Label(XTitle, textBrush);
        xTitle.FontWeight = FontWeights.SemiBold;
        Canvas.SetLeft(xTitle, MarginLeft + plotW / 2 - 60);
        Canvas.SetTop(xTitle, MarginTop + plotH + 18);
        xTitle.Width = 120;
        xTitle.TextAlignment = TextAlignment.Center;
        Plot.Children.Add(xTitle);

        var yTitle = Label(YTitle, textBrush);
        yTitle.FontWeight = FontWeights.SemiBold;
        Canvas.SetLeft(yTitle, 0);
        Canvas.SetTop(yTitle, -2);
        Plot.Children.Add(yTitle);

        for (var i = 0; i < series.Count; i++)
        {
            var s = series[i];
            if (s.Points.Count == 0) continue;
            var brush = ColorOf(i);
            var px = ChartLayout.ToPixels(s.Points, xMin, xMax, yMin, yMax, plotW, plotH);

            var line = new Polyline { Stroke = brush, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            foreach (var (x, y) in px) line.Points.Add(new Point(MarginLeft + x, MarginTop + y));
            Plot.Children.Add(line);

            for (var j = 0; j < px.Count; j++)
            {
                var dot = new Ellipse { Width = DotRadius * 2, Height = DotRadius * 2, Fill = brush };
                Canvas.SetLeft(dot, MarginLeft + px[j].X - DotRadius);
                Canvas.SetTop(dot, MarginTop + px[j].Y - DotRadius);
                ToolTipService.SetToolTip(dot, $"{s.Name}: {s.Points[j].Y:0.0} ({XTitle} {Format(s.Points[j].X)})");
                Plot.Children.Add(dot);
            }
        }
    }

    private static string Format(double v) => v.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);

    private static TextBlock Label(string text, Brush brush) =>
        new() { Text = text, Foreground = brush, FontSize = 12, IsHitTestVisible = false };

    private static Line Line(double x1, double y1, double x2, double y2, Brush stroke) =>
        new() { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = stroke, StrokeThickness = 1, IsHitTestVisible = false };
}
