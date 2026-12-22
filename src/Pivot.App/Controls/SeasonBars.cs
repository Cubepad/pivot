using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Scores;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>
/// A season game by game: a bar for each, as high as the chosen stat, with a line at the season's average. Pointing at a
/// bar says which game it is and clicking it opens the game. Performance scores keep their own colours.
/// </summary>
public sealed partial class SeasonBars : UserControl
{
    private const double Left = 36, Top = 8;
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private IReadOnlyList<GameLogRow> _games = [];
    private Func<GameLogRow, double?> _value = _ => null;
    private string _unit = "";
    private bool _scores;

    public SeasonBars()
    {
        IsTabStop = false;
        Height = 180;
        Content = _canvas;
        SizeChanged += (_, _) => Draw();
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(Draw);
    }

    /// <summary>Raised with the id of the game whose bar was clicked.</summary>
    public event EventHandler<string>? Open;

    /// <param name="unit">What the number is, for the tooltip: "points".</param>
    /// <param name="scores">The stat is the performance score, whose bars take its colours.</param>
    public void Show(IReadOnlyList<GameLogRow> games, Func<GameLogRow, double?> value, string unit, bool scores)
    {
        (_games, _value, _unit, _scores) = (games, value, unit, scores);
        Draw();
    }

    private static SolidColorBrush Solid(Pivot.Core.Teams.Rgb c) => new(Windows.UI.Color.FromArgb(255, c.R, c.G, c.B));

    private string Text(double v) => _scores ? PerformanceScore.Text(v) : v.ToString("0.#", CultureInfo.CurrentCulture);

    private void Draw()
    {
        _canvas.Children.Clear();
        var (width, height) = (ActualWidth - Left, ActualHeight - Top);
        var values = _games.Select(_value).ToList();
        var known = values.OfType<double>().ToList();
        if (width <= 0 || height <= 0 || known.Count == 0) return;

        var top = _scores ? 10 : Math.Max(1, known.Max());
        double Y(double v) => Top + height * (1 - Math.Clamp(v / top, 0, 1));
        var step = Math.Min(width / _games.Count, 40); // a few games don't become slabs
        var bar = Math.Max(1, step - Math.Clamp(step * 0.25, 1, 6));
        var dark = ActualTheme != ElementTheme.Light;
        var plain = Themed("Border", "Background", "AccentFillColorDefaultBrush");

        for (var i = 0; i < _games.Count; i++)
        {
            if (values[i] is not { } v) continue;
            var g = _games[i];
            var fill = Solid(PerformanceScore.Tier(v) == ScoreTier.Legendary ? ScoreColors.Legendary(dark).Edge : ScoreColors.Hue(v));
            var shown = new Border { Width = bar, Height = Math.Max(2, Top + height - Y(v)), CornerRadius = new CornerRadius(Math.Min(3, bar / 3), Math.Min(3, bar / 3), 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
            if (_scores) shown.Background = fill;
            else shown.Style = plain;
            // The whole column answers the pointer, so a short bar is as easy to hit as a tall one.
            var column = new Grid { Width = step, Height = height + Top, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { shown } };
            var text = $"{g.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)} {g.Matchup}, {(g.Result == "W" ? "won" : "lost")}\n{Text(v)} {_unit}";
            ToolTipService.SetToolTip(column, text);
            column.PointerEntered += (_, _) => shown.Opacity = 0.7;
            column.PointerExited += (_, _) => shown.Opacity = 1;
            column.Tapped += (_, _) => Open?.Invoke(this, g.GameId);
            Canvas.SetLeft(column, Left + i * step);
            _canvas.Children.Add(column);
        }

        var average = _scores ? PerformanceScore.Average(values)!.Value : known.Average();
        var line = new Border { Width = step * _games.Count, Height = 1, IsHitTestVisible = false, Style = Themed("Border", "Background", "TextFillColorPrimaryBrush") };
        line.Opacity = 0.7;
        Canvas.SetLeft(line, Left);
        Canvas.SetTop(line, Y(average));
        _canvas.Children.Add(line);
        Label(_scores ? PerformanceScore.AverageText(average) : average.ToString("0.0", CultureInfo.CurrentCulture), Y(average), "TextFillColorPrimaryBrush");
        // The top and bottom of the scale, unless the average's own label is in the way.
        foreach (var v in new[] { top, 0 })
            if (Math.Abs(Y(v) - Y(average)) > 18) Label(v.ToString("0", CultureInfo.CurrentCulture), Y(v), "TextFillColorTertiaryBrush");
        AutomationProperties.SetName(this, $"{_games.Count} games, average {Text(average)} {_unit}, highest {Text(known.Max())}. The game log lists every game.");
    }

    private void Label(string text, double y, string brush)
    {
        var label = new TextBlock { Text = text, Width = Left - 8, TextAlignment = TextAlignment.Right, FontSize = 12, IsHitTestVisible = false, Style = Themed("TextBlock", "Foreground", brush) };
        Canvas.SetTop(label, Math.Clamp(y - 8, 0, ActualHeight - 16));
        _canvas.Children.Add(label);
    }

    /// <summary>A style whose brush follows the element's own theme, which a brush read from code doesn't.</summary>
    private static Style Themed(string type, string property, string brush) => (Style)Microsoft.UI.Xaml.Markup.XamlReader.Load(
        $"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='{type}'><Setter Property='{property}' Value='{{ThemeResource {brush}}}'/></Style>");
}
