using System.Diagnostics;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Scores;
using Pivot.Core.Teams;
using Windows.UI;

namespace Pivot.App.Controls;

/// <summary>
/// The way up to a good score, with more to it the better the score is (<see cref="ScoreStep"/>):
/// <list type="bullet">
/// <item>a 7 counts up its last whole point;</item>
/// <item>an 8 counts from 6, where every score starts, through the scale's colours, and a thin line runs along the badge's edge as far as
/// the score is on the way to 10;</item>
/// <item>a 9 takes longer, with a bolder line, and its last tenth rolls up as on a scoreboard;</item>
/// <item>a 10 closes the line, from blue to purple, all the way around. The 10 rolls up and a light runs around the line, twice for a 10+.</item>
/// </list>
/// All of it stays inside the badge, on the badge's own quiet colours.
/// </summary>
internal sealed class ScoreClimb
{
    /// <summary>How one step moves. Times are in milliseconds.</summary>
    /// <param name="Rise">How long the number counts.</param>
    /// <param name="Hold">How long it stands before the last bit rolls up.</param>
    /// <param name="Roll">How long that takes; 0 for none.</param>
    /// <param name="Stay">How long the line stays after that.</param>
    /// <param name="Fade">How long it takes to go.</param>
    /// <param name="Line">Its thickness; 0 for none.</param>
    private readonly record struct Pace(int Rise, int Hold, int Roll, int Stay, int Fade, float Line);

    private const double From = 6, Nearly = 9.9;
    private const int Appear = 220, Lap = 850;

    private readonly Border _box;
    private readonly TextBlock _number;
    private readonly Pace _pace;
    private readonly double _from, _to, _share;
    private readonly int _wait, _laps;
    private readonly bool _average, _dark;
    private readonly Action<bool> _done;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly TextBlock _running;
    private readonly Grid _face; // the number itself, on the badge's own colours
    private readonly SolidColorBrush _fill = new(), _edge = new(), _text = new();
    private readonly Brush _restFill, _restEdge;
    private readonly Visual _whole;
    private readonly CompositionRoundedRectangleGeometry? _line, _light;
    private readonly CompositionColorBrush? _lineColor;
    private readonly ShapeVisual? _lines, _lights;
    private bool _over;

    /// <param name="box">The badge as it stays, already laid out.</param>
    /// <param name="number">Its number.</param>
    /// <param name="step">Any but the first, which has no way up.</param>
    /// <param name="wait">Milliseconds before it starts.</param>
    /// <param name="done">Told once whether it came to its end, with the badge back as it was.</param>
    public ScoreClimb(Border box, TextBlock number, double score, bool average, ScoreStep step, bool dark, int wait, Action<bool> done)
    {
        (_box, _number, _average, _dark, _wait, _done) = (box, number, average, dark, wait, done);
        (_restFill, _restEdge) = (box.Background, box.BorderBrush);
        _laps = step switch { ScoreStep.Ten => 1, ScoreStep.Legendary => 2, _ => 0 };
        _pace = step switch
        {
            ScoreStep.Seven => new(450, 0, 0, 0, 0, 0),
            ScoreStep.Eight => new(750, 0, 0, 200, 400, 1.25f),
            ScoreStep.Nine => new(950, 120, 300, 350, 500, 1.75f),
            _ => new(1050, 220, 340, 150 + _laps * Lap, 700, 1.75f),
        };
        // The way ends where the last bit rolls in, or at the score itself.
        _to = _laps > 0 ? Nearly : _pace.Roll > 0 ? score - (average ? 0.01 : 0.1) : score;
        _from = step == ScoreStep.Seven ? score - 1 : From;
        _share = _laps > 0 ? 1 : Math.Clamp((score - From) / (PerformanceScore.Ten - From), 0, 1);
        var (width, height) = (box.ActualWidth, box.ActualHeight);

        _running = new TextBlock
        {
            Style = number.Style, FontSize = number.FontSize, FontWeight = number.FontWeight, Foreground = _text,
            HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap,
        };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_running, FontNumeralAlignment.Tabular);
        // The number leaves the box for its own layer, and comes back in End.
        box.Child = null;
        _face = new Grid { Background = _restFill, Children = { number }, Translation = new Vector3(0, (float)height, 0) };
        // As wide as the score makes it from the start, so nothing beside it moves.
        (box.Width, box.Padding) = (width, new Thickness(0));
        (box.Background, box.BorderBrush) = (_fill, _edge);
        box.Child = new Grid { Children = { _running, _face } };

        _whole = ElementCompositionPreview.GetElementVisual(box);
        if (_pace.Line > 0)
        {
            var compositor = _whole.Compositor;
            var size = new Vector2((float)width, (float)height);

            (ShapeVisual, CompositionRoundedRectangleGeometry) Around(CompositionBrush brush)
            {
                var path = compositor.CreateRoundedRectangleGeometry();
                path.Offset = new Vector2(_pace.Line / 2);
                path.Size = size - new Vector2(_pace.Line);
                path.CornerRadius = new Vector2((float)box.CornerRadius.TopLeft - _pace.Line / 2);
                path.TrimEnd = 0;
                var shape = compositor.CreateSpriteShape(path);
                (shape.StrokeBrush, shape.StrokeThickness) = (brush, _pace.Line);
                var drawing = compositor.CreateShapeVisual();
                drawing.Size = size;
                drawing.Shapes.Add(shape);
                return (drawing, path);
            }

            var all = compositor.CreateContainerVisual();
            all.Size = size;
            if (_laps > 0)
            {
                var blend = compositor.CreateLinearGradientBrush();
                blend.ColorStops.Add(compositor.CreateColorGradientStop(0, Of(Rgb.Parse(_laps > 1 ? "9B6CFF" : "4C8DFF"))));
                blend.ColorStops.Add(compositor.CreateColorGradientStop(1, Of(Rgb.Parse("B45CFF"))));
                (_lines, _line) = Around(blend);
                (_lights, _light) = Around(compositor.CreateColorBrush(Of(Rgb.Parse(dark ? "EDE4FF" : "4C1D95"))));
                _lights.Opacity = 0;
                all.Children.InsertAtTop(_lines);
                all.Children.InsertAtTop(_lights);
            }
            else
            {
                (_lines, _line) = Around(_lineColor = compositor.CreateColorBrush());
                all.Children.InsertAtTop(_lines);
            }
            ElementCompositionPreview.SetElementChildVisual(box, all);
        }

        Show(-_wait);
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        var time = _clock.ElapsedMilliseconds - _wait;
        if (time >= Math.Max(Appear, _pace.Rise + _pace.Hold + _pace.Roll + _pace.Stay + _pace.Fade)) End(true);
        else Show(time);
    }

    private void Show(double time)
    {
        // A 10 stands there from the start; the others fade in as they begin.
        if (_laps == 0) _whole.Opacity = (float)Math.Clamp(time / Appear, 0, 1);
        // Quick at first and ever slower towards the end.
        var risen = 1 - Math.Pow(1 - Math.Clamp(time / _pace.Rise, 0, 1), 2.2);
        var landed = time - _pace.Rise - _pace.Hold;
        if (landed < _pace.Roll || _pace.Roll == 0)
        {
            var score = _from + (_to - _from) * risen;
            var look = ScoreColors.Look(score, _dark);
            (_fill.Color, _edge.Color, _text.Color) = (Of(look.Fill), Of(look.Edge), Of(look.Text));
            if (_lineColor != null) _lineColor.Color = Of(look.Text);
            var text = _average ? PerformanceScore.AverageText(score) : PerformanceScore.Text(score);
            if (_running.Text != text) _running.Text = text;
        }
        // A 10's line closes only as the 10 comes.
        if (_line != null) _line.TrimEnd = (float)(_laps > 0 ? 0.9 * risen + 0.1 * Math.Clamp(landed / 150, 0, 1) : _share * risen);
        if (landed < 0) return;

        if (_pace.Roll > 0)
        {
            var height = (float)_box.ActualHeight;
            var rolled = (float)(1 - Math.Pow(1 - Math.Clamp(landed / _pace.Roll, 0, 1), 3));
            _face.Translation = new Vector3(0, height * (1 - rolled), 0);
            _running.Translation = new Vector3(0, -height * rolled, 0);
        }
        var there = landed - _pace.Roll;
        if (there < 0) return;
        if (_light != null && _lights != null)
        {
            // It grows out of the line's start, runs around and draws back into it.
            var run = Math.Clamp(there / (_laps * Lap), 0, 1);
            var way = run * run * (3 - 2 * run) * _laps;
            _light.TrimOffset = (float)(way % 1);
            _light.TrimEnd = (float)(0.28 * Math.Sin(Math.PI * run));
            _lights.Opacity = run is > 0 and < 1 ? 1 : 0;
        }
        if (_lines != null && _pace.Fade > 0)
        {
            var t = Math.Clamp((there - _pace.Stay) / _pace.Fade, 0, 1);
            _lines.Opacity = (float)(1 - t * t * (3 - 2 * t));
        }
    }

    /// <summary>Puts the badge back together at once.</summary>
    /// <param name="whole">It has run to its end.</param>
    public void End(bool whole = false)
    {
        if (_over) return;
        _over = true;
        CompositionTarget.Rendering -= OnRendering;
        if (_lines != null) ElementCompositionPreview.SetElementChildVisual(_box, null);
        _whole.Opacity = 1;
        _box.Child = null;
        _face.Children.Clear();
        _box.Child = _number;
        _box.Width = double.NaN;
        (_box.Background, _box.BorderBrush) = (_restFill, _restEdge);
        _done(whole);
    }

    private static Color Of(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);
}
