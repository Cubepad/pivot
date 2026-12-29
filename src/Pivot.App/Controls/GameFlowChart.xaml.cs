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
/// away colour, runs shaded, quarters marked. With <see cref="ShowsChances"/> it draws each team's chance of winning the same way.
/// Geometry comes from <see cref="FlowLayout"/>.
/// </summary>
public sealed partial class GameFlowChart : UserControl
{
    private const double MarginLeft = 68, MarginRight = 8, MarginBottom = 22;
    private const double FillOpacity = 0.7, RunOpacity = 0.15, MinRunWidth = 4;
    private const double LabelRowHeight = 21, LabelGap = 4;
    private const int MostLabelRows = 3;

    public static readonly DependencyProperty FlowProperty = Register(nameof(Flow), typeof(GameFlow), null);
    public static readonly DependencyProperty SummaryProperty = Register(nameof(Summary), typeof(FlowSummary), null);
    public static readonly DependencyProperty HomeTeamIdProperty = Register(nameof(HomeTeamId), typeof(int), 0);
    public static readonly DependencyProperty AwayTeamIdProperty = Register(nameof(AwayTeamId), typeof(int), 0);
    public static readonly DependencyProperty SeasonProperty = Register(nameof(Season), typeof(string), "");
    public static readonly DependencyProperty HomeAbbrProperty = Register(nameof(HomeAbbr), typeof(string), "Home");
    public static readonly DependencyProperty AwayAbbrProperty = Register(nameof(AwayAbbr), typeof(string), "Away");

    /// <summary>Where the plot starts: lower with a row or more of run labels above it.</summary>
    private double MarginTop = 8;
    private WinChances? _chances;
    private bool _showsChances;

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

    /// <summary>The chances to draw while <see cref="ShowsChances"/> is on; the flow is needed for the length of the game either way.</summary>
    public WinChances? Chances
    {
        get => _chances;
        set
        {
            if (ReferenceEquals(_chances, value)) return;
            _chances = value;
            if (_showsChances) Redraw();
        }
    }

    public bool ShowsChances
    {
        get => _showsChances;
        set
        {
            if (_showsChances == value) return;
            _showsChances = value;
            Redraw();
        }
    }

    /// <summary>The chances being drawn; null while it is the score.</summary>
    private WinChances? Drawn => _showsChances ? _chances : null;

    private double PlotWidth => Plot.ActualWidth - MarginLeft - MarginRight;
    private double PlotHeight => Plot.ActualHeight - MarginTop - MarginBottom;

    private void Plot_SizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        Plot.Children.Clear();
        HideHover();

        var summary = Summary;
        AutomationProperties.SetName(this, Drawn is { } c
            ? $"Chance of winning: {HomeAbbr} between {WinChances.Text(c.Lowest(true).Home)} and {WinChances.Text(c.Lowest(false).Home)}"
            : summary is null
            ? "Game flow"
            : $"Game flow: largest lead {HomeAbbr} {summary.LargestHomeLead}, {AwayAbbr} {summary.LargestAwayLead}");

        var flow = Flow;
        if (flow is null || flow.Points.Count == 0) return;
        var w = PlotWidth;
        if (w <= 0) return;

        var textBrush = TextProbe.Background ?? new SolidColorBrush(Microsoft.UI.Colors.Gray);
        var lineBrush = LineProbe.Background ?? textBrush;
        var gridBrush = GridProbe.Background ?? new SolidColorBrush(Microsoft.UI.Colors.DimGray);
        var (homeBrush, awayBrush) = TeamBrushes.ForGame(HomeTeamId, AwayTeamId, Season, ActualTheme);

        // The labels of the runs have rows of their own above the plot, where neither the fills nor another label can cover them.
        var runs = Drawn is not null || summary is null ? [] : summary.Runs.Where(r => r.StartIndex >= 0 && r.EndIndex < flow.Points.Count).ToList();
        var bands = new List<(double X, double Width)>();
        var steps = runs.Count == 0 ? [] : FlowLayout.Build(flow, w, 100).Steps;
        foreach (var run in runs)
        {
            // StartIndex is the point before the run; the band starts at its first score and ends at its last.
            var x1 = steps[2 * Math.Min(run.StartIndex + 1, run.EndIndex)].X;
            var width = Math.Max(MinRunWidth, steps[2 * run.EndIndex].X - x1); // a run inside a few seconds is still visible
            bands.Add((Math.Max(0, Math.Min(x1, w - width)), width));
        }
        var labels = runs.Select(r => RunLabel(r, r.Home ? homeBrush : awayBrush)).ToList();
        var places = LabelRows.Place(labels.Select((l, i) => (bands[i].X + bands[i].Width / 2, l.DesiredSize.Width, runs[i].Points)).ToList(), w, LabelGap, MostLabelRows);
        var rows = places.Max(p => p?.Row + 1) ?? 0;
        MarginTop = 8 + rows * LabelRowHeight;

        var h = PlotHeight;
        if (h <= 0) return;

        var g = Drawn is { } chances ? FlowLayout.Build(chances, flow.Periods, flow.Until, w, h) : FlowLayout.Build(flow, w, h);
        var zeroY = MarginTop + g.ZeroY;

        // Runs first, so the fills and line sit on top of the shading.
        for (var i = 0; i < runs.Count; i++)
        {
            // Up to its label, so that it's clear which run it names.
            var top = places[i] is { } p ? MarginTop - 8 - p.Row * LabelRowHeight : MarginTop;
            var band = new Rectangle
            {
                Width = bands[i].Width, Height = MarginTop + h - top, Fill = runs[i].Home ? homeBrush : awayBrush,
                Opacity = RunOpacity, IsHitTestVisible = false,
            };
            Canvas.SetLeft(band, MarginLeft + bands[i].X);
            Canvas.SetTop(band, top);
            Plot.Children.Add(band);
        }
        for (var i = 0; i < runs.Count; i++)
        {
            if (places[i] is not { } p) continue; // the pointer still tells of it
            Canvas.SetLeft(labels[i], MarginLeft + p.X);
            Canvas.SetTop(labels[i], (rows - 1 - p.Row) * LabelRowHeight);
            Plot.Children.Add(labels[i]);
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
        var (sign, unit) = Drawn is null ? ("+", "") : ("", "%");
        AddAxisLabel($"{HomeAbbr} {sign}{max}{unit}", MarginTop - 2, textBrush);
        AddAxisLabel(Drawn is null ? "0" : "50%", zeroY - 9, textBrush);
        AddAxisLabel($"{AwayAbbr} {sign}{max}{unit}", MarginTop + h - 16, textBrush);
    }

    private string RunText(Pivot.Core.Games.Run run) => $"{(run.Home ? HomeAbbr : AwayAbbr)} {run.Points}\u20130";

    /// <summary>"LAC 11–0" in a box with the team's colour around it, measured.</summary>
    private Border RunLabel(Pivot.Core.Games.Run run, Brush team)
    {
        var label = new Border
        {
            Height = LabelRowHeight - 2, Padding = new Thickness(5, 0, 5, 0), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            BorderBrush = team, Background = LabelProbe.Background, IsHitTestVisible = false,
            Child = new TextBlock { Text = RunText(run), Foreground = LineProbe.Background, FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
        };
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return label;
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

        var score = $"{AwayAbbr} {p.Away} \u2013 {HomeAbbr} {p.Home}";
        HoverText.Text = Drawn is { Points: { Count: > 0 } points }
            ? Said(points.LastOrDefault(c => c.Elapsed <= x / w * FlowLayout.TotalSeconds(flow.Periods)) ?? points[0], score)
            : $"{Clock.PeriodLabel(p.Period)} {p.Clock} \u00B7 {score}{(Summary?.Runs.FirstOrDefault(r => i > r.StartIndex && i <= r.EndIndex) is { } run ? $" \u00B7 {RunText(run)} run" : "")}";
        HoverTip.Visibility = Visibility.Visible;
        HoverTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var tipW = HoverTip.DesiredSize.Width;
        // Right of the pointer unless that would run off the plot, then left of it.
        var left = pos.X + 10 + tipW <= Plot.ActualWidth ? pos.X + 10 : Math.Max(0, pos.X - 10 - tipW);
        Canvas.SetLeft(HoverTip, left);
        Canvas.SetTop(HoverTip, MarginTop + 4);
    }

    /// <summary>"Q3 4:21 · TOR 62% to win · NOP 71 – TOR 78", of whichever team is ahead in chances.</summary>
    private string Said(WinPoint chance, string score) =>
        $"{Rotations.At(chance.Elapsed, end: true)} \u00B7 {(chance.Home >= 0.5 ? HomeAbbr : AwayAbbr)} {WinChances.Text(Math.Max(chance.Home, 1 - chance.Home))} to win \u00B7 {score}";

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
