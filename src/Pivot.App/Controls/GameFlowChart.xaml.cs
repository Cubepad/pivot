using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Pivot.Core.Charts;
using Pivot.Core.Games;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// Score margin over a game (home − away): home lead filled above zero in the home colour, away lead below in the
/// away colour, runs shaded, quarters marked. Geometry comes from <see cref="FlowLayout"/>.
/// </summary>
public sealed partial class GameFlowChart : UserControl
{
    private const double MarginLeft = 60, MarginRight = 8, MarginTop = 8, MarginBottom = 22;
    private const double FillOpacity = 0.7, RunOpacity = 0.15, MinRunWidth = 4;

    public static readonly DependencyProperty FlowProperty = Register(nameof(Flow), typeof(GameFlow), null);
    public static readonly DependencyProperty SummaryProperty = Register(nameof(Summary), typeof(FlowSummary), null);
    public static readonly DependencyProperty HomeTeamIdProperty = Register(nameof(HomeTeamId), typeof(int), 0);
    public static readonly DependencyProperty AwayTeamIdProperty = Register(nameof(AwayTeamId), typeof(int), 0);
    public static readonly DependencyProperty SeasonProperty = Register(nameof(Season), typeof(string), "");
    public static readonly DependencyProperty HomeAbbrProperty = Register(nameof(HomeAbbr), typeof(string), "Home");
    public static readonly DependencyProperty AwayAbbrProperty = Register(nameof(AwayAbbr), typeof(string), "Away");

    private static DependencyProperty Register(string name, Type type, object? fallback) =>
        DependencyProperty.Register(name, type, typeof(GameFlowChart),
            new PropertyMetadata(fallback, (d, _) => ((GameFlowChart)d).Redraw()));

    public GameFlowChart()
    {
        InitializeComponent();
        // Enqueue so the ThemeResource probes have picked up the new theme before we read them.
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(Redraw);
    }

    public GameFlow? Flow { get => (GameFlow?)GetValue(FlowProperty); set => SetValue(FlowProperty, value); }
    public FlowSummary? Summary { get => (FlowSummary?)GetValue(SummaryProperty); set => SetValue(SummaryProperty, value); }
    public int HomeTeamId { get => (int)GetValue(HomeTeamIdProperty); set => SetValue(HomeTeamIdProperty, value); }
    public int AwayTeamId { get => (int)GetValue(AwayTeamIdProperty); set => SetValue(AwayTeamIdProperty, value); }
    public string Season { get => (string)GetValue(SeasonProperty); set => SetValue(SeasonProperty, value); }
    public string HomeAbbr { get => (string)GetValue(HomeAbbrProperty); set => SetValue(HomeAbbrProperty, value); }
    public string AwayAbbr { get => (string)GetValue(AwayAbbrProperty); set => SetValue(AwayAbbrProperty, value); }

    private double PlotWidth => Plot.ActualWidth - MarginLeft - MarginRight;
    private double PlotHeight => Plot.ActualHeight - MarginTop - MarginBottom;

    private void Plot_SizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        Plot.Children.Clear();
        HideHover();

        var summary = Summary;
        AutomationProperties.SetName(this, summary is null
            ? "Game flow"
            : $"Game flow: largest lead {HomeAbbr} {summary.LargestHomeLead}, {AwayAbbr} {summary.LargestAwayLead}");

        var flow = Flow;
        if (flow is null || flow.Points.Count == 0) return;
        var w = PlotWidth;
        var h = PlotHeight;
        if (w <= 0 || h <= 0) return;

        var textBrush = TextProbe.Background ?? new SolidColorBrush(Microsoft.UI.Colors.Gray);
        var lineBrush = LineProbe.Background ?? textBrush;
        var gridBrush = GridProbe.Background ?? new SolidColorBrush(Microsoft.UI.Colors.DimGray);
        var (homeBrush, awayBrush) = TeamBrushes.ForGame(HomeTeamId, AwayTeamId, Season, ActualTheme);

        var g = FlowLayout.Build(flow, w, h);
        var zeroY = MarginTop + g.ZeroY;

        // Runs first, so the fills and line sit on top of the shading.
        if (summary is not null)
        {
            foreach (var run in summary.Runs)
            {
                if (run.StartIndex < 0 || run.EndIndex >= flow.Points.Count) continue;
                // StartIndex is the point before the run; the band starts at its first score and ends at its last.
                var first = Math.Min(run.StartIndex + 1, run.EndIndex);
                var x1 = MarginLeft + g.Steps[2 * first].X;
                var x2 = MarginLeft + g.Steps[2 * run.EndIndex].X;
                var width = Math.Max(MinRunWidth, x2 - x1); // a run inside a few seconds is still visible
                x1 = Math.Max(MarginLeft, Math.Min(x1, MarginLeft + w - width));
                var band = new Rectangle
                {
                    Width = width, Height = h, Fill = run.Home ? homeBrush : awayBrush,
                    Opacity = RunOpacity, IsHitTestVisible = false,
                };
                Canvas.SetLeft(band, x1);
                Canvas.SetTop(band, MarginTop);
                Plot.Children.Add(band);

                var label = Label($"{(run.Home ? HomeAbbr : AwayAbbr)} {run.Points}\u20130", textBrush, 11);
                Canvas.SetLeft(label, x1 + 2);
                Canvas.SetTop(label, run.Home ? MarginTop + 2 : MarginTop + h - 17);
                Plot.Children.Add(label);
            }
        }

        // Quarter lines and labels.
        foreach (var (x, text) in g.PeriodMarks)
        {
            var px = MarginLeft + x;
            Plot.Children.Add(Line(px, MarginTop, px, MarginTop + h, gridBrush, 1));
            var label = Label(text, textBrush, 12);
            Canvas.SetLeft(label, px + 4);
            Canvas.SetTop(label, MarginTop + h + 3);
            Plot.Children.Add(label);
        }

        // Two fills from the step line, each clamped to the zero line on the other side. Exact for a step line.
        Plot.Children.Add(Fill(g, MarginLeft, MarginTop, above: true, homeBrush));
        Plot.Children.Add(Fill(g, MarginLeft, MarginTop, above: false, awayBrush));

        Plot.Children.Add(Line(MarginLeft, zeroY, MarginLeft + w, zeroY, gridBrush, 1));

        var step = new Polyline { Stroke = lineBrush, StrokeThickness = 1.5, IsHitTestVisible = false };
        foreach (var (x, y) in g.Steps) step.Points.Add(new Point(MarginLeft + x, MarginTop + y));
        Plot.Children.Add(step);

        // Y axis: ±max with each team on its side.
        var max = g.MaxAbsMargin.ToString("0", System.Globalization.CultureInfo.CurrentCulture);
        AddAxisLabel($"{HomeAbbr} +{max}", MarginTop - 2, textBrush);
        AddAxisLabel("0", zeroY - 9, textBrush);
        AddAxisLabel($"{AwayAbbr} +{max}", MarginTop + h - 16, textBrush);
    }

    private static Polygon Fill(FlowGeometry g, double left, double top, bool above, Brush brush)
    {
        var poly = new Polygon { Fill = brush, Opacity = FillOpacity, IsHitTestVisible = false };
        var zero = top + g.ZeroY;
        poly.Points.Add(new Point(left + g.Steps[0].X, zero));
        foreach (var (x, y) in g.Steps)
        {
            var py = top + (above ? Math.Min(y, g.ZeroY) : Math.Max(y, g.ZeroY));
            poly.Points.Add(new Point(left + x, py));
        }
        poly.Points.Add(new Point(left + g.Steps[^1].X, zero));
        return poly;
    }

    private void AddAxisLabel(string text, double top, Brush brush)
    {
        var label = Label(text, brush, 12);
        label.Width = MarginLeft - 6;
        label.TextAlignment = TextAlignment.Right;
        Canvas.SetLeft(label, 0);
        Canvas.SetTop(label, top);
        Plot.Children.Add(label);
    }

    private void Plot_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var flow = Flow;
        var w = PlotWidth;
        var h = PlotHeight;
        var pos = e.GetCurrentPoint(Plot).Position;
        var x = pos.X - MarginLeft;
        if (flow is null || flow.Points.Count == 0 || w <= 0 || h <= 0 || x < 0 || x > w)
        {
            HideHover();
            return;
        }

        var i = FlowLayout.Nearest(flow, x, w);
        if (i < 0) { HideHover(); return; }
        var p = flow.Points[i];

        HoverLine.X1 = HoverLine.X2 = pos.X;
        HoverLine.Y1 = MarginTop;
        HoverLine.Y2 = MarginTop + h;
        HoverLine.Visibility = Visibility.Visible;

        HoverText.Text = $"{Clock.PeriodLabel(p.Period)} {p.Clock} \u00B7 {AwayAbbr} {p.Away} \u2013 {HomeAbbr} {p.Home}";
        HoverTip.Visibility = Visibility.Visible;
        HoverTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var tipW = HoverTip.DesiredSize.Width;
        // Right of the pointer unless that would run off the plot, then left of it.
        var left = pos.X + 10 + tipW <= Plot.ActualWidth ? pos.X + 10 : Math.Max(0, pos.X - 10 - tipW);
        Canvas.SetLeft(HoverTip, left);
        Canvas.SetTop(HoverTip, MarginTop + 4);
    }

    private void Plot_PointerExited(object sender, PointerRoutedEventArgs e) => HideHover();

    private void HideHover()
    {
        HoverLine.Visibility = Visibility.Collapsed;
        HoverTip.Visibility = Visibility.Collapsed;
    }

    private static TextBlock Label(string text, Brush brush, double size) =>
        new() { Text = text, Foreground = brush, FontSize = size, IsHitTestVisible = false };

    private static Line Line(double x1, double y1, double x2, double y2, Brush stroke, double thickness) =>
        new() { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = stroke, StrokeThickness = thickness, IsHitTestVisible = false };
}
