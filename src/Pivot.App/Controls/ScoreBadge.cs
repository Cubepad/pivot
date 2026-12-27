using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Scores;
using Pivot.Core.Teams;

namespace Pivot.App.Controls;

/// <summary>
/// A performance score: a dark tint of its colour with a clear edge (<see cref="ScoreColors"/>). A 10 blends softly from blue
/// to purple; a 10+ is purple and, with <see cref="ShowLabel"/>, has the word "Legendary". Without a score (NaN) it is a plain dash.
/// The first time a score comes into view on a page, its badge fades in while the number rises into place; from 7 on the
/// badge climbs to it instead, with more to it at every whole number up to 10 (<see cref="ScoreClimb"/>).
/// </summary>
public sealed partial class ScoreBadge : UserControl
{
    public static readonly DependencyProperty ScoreProperty = Register(nameof(Score), typeof(double), double.NaN);
    public static readonly DependencyProperty SizeProperty = Register(nameof(Size), typeof(double), 14.0);
    public static readonly DependencyProperty ShowLabelProperty = Register(nameof(ShowLabel), typeof(bool), false);

    public static readonly DependencyProperty IsAverageProperty = Register(nameof(IsAverage), typeof(bool), false);

    private static DependencyProperty Register(string name, Type type, object fallback) =>
        DependencyProperty.Register(name, type, typeof(ScoreBadge), new PropertyMetadata(fallback, (d, _) => ((ScoreBadge)d).Update()));

    private readonly TextBlock _text = new()
    {
        Style = (Style)Application.Current.Resources["StatHeaderTextStyle"], // secondary, for the dash
        HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap,
    };
    private readonly TextBlock _label = new() { Text = "Legendary", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _box;
    private double _shown = double.NaN; // the score it last moved for, or waits to
    private bool _waiting; // for its place on screen
    private ScoreClimb? _climb;
    private object? _entering; // stands for the small movement that is on

    public ScoreBadge()
    {
        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_text, Microsoft.UI.Xaml.FontNumeralAlignment.Tabular);
        _box = new Border { Child = _text, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(4) };
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _box, _label } };
        ActualThemeChanged += (_, _) =>
        {
            // The tints follow it. A climb starts again: a badge that comes into a page of the other theme is told so just as it begins.
            var climbing = _climb != null;
            Update();
            if (climbing) ComeIn();
        };
        Unloaded += (_, _) =>
        {
            LayoutUpdated -= OnLayoutUpdated;
            EndMotion();
        };
        Update();
    }

    /// <summary>The full score, which can pass 10; NaN for none.</summary>
    public double Score { get => (double)GetValue(ScoreProperty); set => SetValue(ScoreProperty, value); }

    /// <summary>The number's font size; the badge grows with it.</summary>
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>Writes "Legendary" beside a 10+, where there is room.</summary>
    public bool ShowLabel { get => (bool)GetValue(ShowLabelProperty); set => SetValue(ShowLabelProperty, value); }

    /// <summary>An average over games: two decimals, and never a 10+.</summary>
    public bool IsAverage { get => (bool)GetValue(IsAverageProperty); set => SetValue(IsAverageProperty, value); }

    /// <summary>Whose score it is, where a page builds its badges again or changes their scores while it is open: each moves once. Without it the score itself tells them apart.</summary>
    public string Key { get; set; } = "";

    /// <summary>Never moves, for a picture.</summary>
    public bool IsStill { get; set; }

    /// <summary>The scores a page has brought in, how many are being climbed to, and the badges that came in together.</summary>
    private sealed class PageScores
    {
        public readonly HashSet<string> Shown = [];
        public int Climbing;
        public long Last;
        public int Row;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DependencyObject, PageScores> Pages = new();
    private const int AtOnce = 30; // more than a screen of them; any others just fade in

    private void WaitForView(bool wait)
    {
        if (_waiting == wait) return;
        _waiting = wait;
        if (wait) EffectiveViewportChanged += OnViewportChanged;
        else EffectiveViewportChanged -= OnViewportChanged;
    }

    /// <summary>Comes with the layout, so before the badge is drawn for the first time, and again as the page scrolls.</summary>
    private void OnViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs e)
    {
        var (view, width, height) = (e.EffectiveViewport, _box.ActualWidth, _box.ActualHeight);
        if (width <= 0 || height <= 0 || view.IsEmpty || view.Width <= 0) return;
        // A 10 waits until all of it shows. The others start with their first bit: one that already shows may not vanish to come in.
        var top = !IsAverage && Tier != ScoreTier.Normal;
        if (top ? view.Top > 0.5 || view.Bottom < height - 0.5 || view.Left > 0.5 || view.Right < width - 0.5
                : view.Top >= height || view.Bottom <= 0 || view.Left >= width || view.Right <= 0) return;
        ComeIn();
    }

    /// <summary>A badge that changes its score where it stands hears of no new place, so it looks for itself once it is laid out.</summary>
    private void OnLayoutUpdated(object? sender, object e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        if (!_waiting || XamlRoot?.Content is not { } root || _box.ActualWidth <= 0) return;
        var at = _box.TransformToVisual(root).TransformBounds(new Windows.Foundation.Rect(0, 0, _box.ActualWidth, _box.ActualHeight));
        if (at.Bottom > 0 && at.Right > 0 && at.Top < XamlRoot.Size.Height && at.Left < XamlRoot.Size.Width) ComeIn();
    }

    /// <summary>The badge's one movement for this score on this page.</summary>
    private void ComeIn()
    {
        WaitForView(false);
        if (IsStill || !Motion.Enabled) return;
        DependencyObject page = this;
        while (page is not Page && VisualTreeHelper.GetParent(page) is { } parent) page = parent;
        var scores = Pages.GetOrCreateValue(page);
        // The same average can stand in a heading and in a table.
        var key = Key.Length > 0 ? Key : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Score:R} {Size}");
        if (scores.Shown.Contains(key)) return;
        // Those that come together follow each other down the page.
        var now = Environment.TickCount64;
        scores.Row = now - scores.Last < 60 ? scores.Row + 1 : 0;
        scores.Last = now;
        var wait = 80 + 25 * Math.Min(scores.Row, 14);
        // Counted once it is over: a page can build its badges a second time before the first are even drawn.
        var step = PerformanceScore.Step(Score, IsAverage);
        if (step != ScoreStep.Plain && scores.Climbing < AtOnce)
        {
            scores.Climbing++;
            _climb = new ScoreClimb(_box, _text, Score, IsAverage, step, ActualTheme != ElementTheme.Light, step >= ScoreStep.Ten ? 300 : wait, whole =>
            {
                scores.Climbing--;
                _climb = null;
                SizeBox();
                if (whole) scores.Shown.Add(key);
            });
            return;
        }
        var entering = _entering = new object();
        Motion.Settle(_box, _text, wait, () =>
        {
            if (_entering != entering) return; // cut short
            _entering = null;
            scores.Shown.Add(key);
        });
    }

    private void EndMotion()
    {
        _climb?.End();
        if (_entering == null) return;
        _entering = null;
        Motion.EndEnter(_box);
        Motion.EndEnter(_text);
    }

    /// <summary>The sizes that follow the number's.</summary>
    private void SizeBox()
    {
        // Close to a square. An average has two decimals, so slightly smaller type.
        _text.FontSize = IsAverage && !double.IsNaN(Score) ? Size * 0.92 : Size;
        _box.Height = Math.Round(Size * 1.8);
        _box.MinWidth = Math.Round(Size * 2.05);
        _box.Padding = new Thickness(Math.Round(Size * 0.15), 0, Math.Round(Size * 0.15), 0);
    }

    private ScoreTier Tier => double.IsNaN(Score) ? ScoreTier.Normal : PerformanceScore.Tier(IsAverage ? Math.Min(Score, PerformanceScore.Ten) : Score);

    private ScoreLook Look
    {
        get
        {
            var dark = ActualTheme != ElementTheme.Light;
            return Tier switch { ScoreTier.Legendary => ScoreColors.Legendary(dark), ScoreTier.Ten => ScoreColors.Ten(dark), _ => ScoreColors.Look(Score, dark) };
        }
    }

    /// <summary>The number and its colours.</summary>
    private void Paint()
    {
        _text.Text = IsAverage ? PerformanceScore.AverageText(Score) : PerformanceScore.Text(Score);
        if (double.IsNaN(Score))
        {
            _box.Background = null;
            _text.ClearValue(TextBlock.ForegroundProperty);
            return;
        }
        var look = Look;
        _box.Background = Tier == ScoreTier.Ten ? Blend(look.Fill, ScoreColors.TenEnd(ActualTheme != ElementTheme.Light)) : Solid(look.Fill);
        (_box.BorderBrush, _text.Foreground) = (Solid(look.Edge), Solid(look.Text));
    }

    private void Update()
    {
        _climb?.End();
        var none = double.IsNaN(Score);
        var tier = Tier;
        var dark = ActualTheme != ElementTheme.Light;
        Paint();
        _text.FontWeight = none ? FontWeights.Normal : FontWeights.SemiBold;
        SizeBox();
        _box.BorderThickness = new Thickness(none ? 0 : 1);
        _label.Visibility = ShowLabel && tier == ScoreTier.Legendary ? Visibility.Visible : Visibility.Collapsed;
        _label.FontSize = Math.Max(12, Size * 0.6);
        _label.Foreground = Solid(ScoreColors.Legendary(dark).Text);

        // A list hands its badges on as it scrolls: another score comes in again.
        if (!_shown.Equals(Score))
        {
            EndMotion();
            _shown = Score;
            WaitForView(!none);
            LayoutUpdated -= OnLayoutUpdated;
            if (!none && IsLoaded) LayoutUpdated += OnLayoutUpdated;
        }

        var spoken = IsAverage ? PerformanceScore.SpokenAverage(Score) : PerformanceScore.Spoken(Score);
        AutomationProperties.SetName(this, spoken);
        ToolTipService.SetToolTip(this, none ? $"Players need {PerformanceScore.MinMinutes} minutes for a performance score" : null);
    }

    private static LinearGradientBrush Blend(Rgb from, Rgb to) => new()
    {
        StartPoint = new Windows.Foundation.Point(0, 0.5), EndPoint = new Windows.Foundation.Point(1, 0.5),
        GradientStops = { new GradientStop { Color = ToColor(from), Offset = 0 }, new GradientStop { Color = ToColor(to), Offset = 1 } },
    };

    // Not shared between badges: a brush keeps track of every element that ever used it, and slows down as pages come and go.
    private static SolidColorBrush Solid(Rgb c) => new(ToColor(c));

    private static Windows.UI.Color ToColor(Rgb c) => Windows.UI.Color.FromArgb(255, c.R, c.G, c.B);
}
