using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Charts;
using Pivot.Core.Games;

namespace Pivot.App.Controls;

/// <summary>
/// Who was on the court when: a line for each player with a bar for each stretch, under their team's heading. Pointing at a bar says
/// when it was and how it went; clicking a name opens the player. The names stand there while the stretches are on their way.
/// </summary>
public sealed partial class RotationChart : UserControl
{
    private const double RowHeight = 26, BarHeight = 14, HeadHeight = 36, FootHeight = 20, NameWidth = 112, MinutesWidth = 48;

    private readonly Canvas _canvas = new();
    private IReadOnlyList<(string Title, bool Home, IReadOnlyList<RotationRow> Rows)> _teams = [];
    private (int Home, int Away, string Season) _colours;
    private int _periods = 4;

    public RotationChart()
    {
        IsTabStop = false;
        Content = _canvas;
        SizeChanged += (_, e) => { if (e.NewSize.Width != e.PreviousSize.Width) Draw(); };
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(Draw);
    }

    /// <summary>Raised with the id of the player whose name was clicked.</summary>
    public event EventHandler<int>? Open;

    /// <summary>Away first, then home.</summary>
    public void Show(IReadOnlyList<(string Title, bool Home, IReadOnlyList<RotationRow> Rows)> teams, int homeId, int awayId, string season, int periods)
    {
        (_teams, _colours, _periods) = (teams, (homeId, awayId, season), periods);
        Height = teams.Sum(t => HeadHeight + t.Rows.Count * RowHeight) + FootHeight;
        Draw();
    }

    private void Draw()
    {
        _canvas.Children.Clear();
        var width = ActualWidth - NameWidth - MinutesWidth;
        if (width <= 0 || _teams.Count == 0) return;
        var (home, away) = TeamBrushes.ForGame(_colours.Home, _colours.Away, _colours.Season, ActualTheme);
        double total = FlowLayout.TotalSeconds(_periods);
        double X(int elapsed) => NameWidth + Math.Clamp(elapsed / total, 0, 1) * width;

        var y = 0.0;
        foreach (var (title, isHome, rows) in _teams)
        {
            Put(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Style = Themed("TextBlock", "Foreground", "TextFillColorPrimaryBrush") }, 0, y + 10);
            y += HeadHeight;
            for (int p = 1, start = 0; p <= _periods; start += Clock.PeriodLength(p++))
                Put(new Border { Width = 1, Height = rows.Count * RowHeight, IsHitTestVisible = false, Style = Themed("Border", "Background", "DividerStrokeColorDefaultBrush") }, X(start), y);
            foreach (var row in rows)
            {
                var name = new HyperlinkButton
                {
                    Padding = new Thickness(0), Height = RowHeight, MaxWidth = NameWidth - 8, IsEnabled = row.PlayerId > 0,
                    Content = new TextBlock { Text = row.ShortName, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap },
                };
                ToolTipService.SetToolTip(name, row.Name);
                AutomationProperties.SetName(name, row.Seconds == 0 ? row.Name : $"{row.Name}, on the court {string.Join("; ", row.Stints.Select(When))}");
                name.Click += (_, _) => Open?.Invoke(this, row.PlayerId);
                Put(name, 0, y);
                Put(new Border { Width = width, Height = 1, IsHitTestVisible = false, Style = Themed("Border", "Background", "DividerStrokeColorDefaultBrush") }, NameWidth, y + RowHeight / 2);
                foreach (var s in row.Stints)
                {
                    var bar = new Border { Height = BarHeight, CornerRadius = new CornerRadius(3), Background = isHome ? home : away, VerticalAlignment = VerticalAlignment.Center };
                    // The whole height of the row answers the pointer.
                    var area = new Grid { Width = Math.Max(3, X(s.To) - X(s.From)), Height = RowHeight, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { bar } };
                    ToolTipService.SetToolTip(area, $"{When(s)}\n{Points(s.Points)}, team {(s.PlusMinus > 0 ? "+" : s.PlusMinus < 0 ? "\u2212" : "")}{Math.Abs(s.PlusMinus)}");
                    area.PointerEntered += (_, _) => bar.Opacity = 0.7;
                    area.PointerExited += (_, _) => bar.Opacity = 1;
                    Put(area, X(s.From), y);
                }
                if (row.Seconds > 0)
                    Put(new TextBlock
                    {
                        Text = Clock.Format(row.Seconds), Width = MinutesWidth - 8, TextAlignment = TextAlignment.Right, FontSize = 12, IsHitTestVisible = false,
                        Style = Themed("TextBlock", "Foreground", "TextFillColorSecondaryBrush"),
                    }, NameWidth + width + 8, y + 5);
                y += RowHeight;
            }
        }
        for (int p = 1, start = 0; p <= _periods; start += Clock.PeriodLength(p++))
            Put(new TextBlock { Text = Clock.PeriodLabel(p), FontSize = 12, IsHitTestVisible = false, Style = Themed("TextBlock", "Foreground", "TextFillColorSecondaryBrush") }, X(start) + 4, y + 3);
    }

    private static string When(Stint s) => $"{Rotations.At(s.From)} to {Rotations.At(s.To, end: true)}, {Clock.Format(s.To - s.From)}";

    private static string Points(int points) => points == 1 ? "1 point" : $"{points} points";

    private void Put(FrameworkElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        _canvas.Children.Add(element);
    }

    private static readonly Dictionary<string, Style> Styles = [];

    /// <summary>A style whose brush follows the element's own theme, which a brush read from code doesn't.</summary>
    private static Style Themed(string type, string property, string brush) => Styles.TryGetValue(type + brush, out var made) ? made
        : Styles[type + brush] = (Style)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            $"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='{type}'><Setter Property='{property}' Value='{{ThemeResource {brush}}}'/></Style>");
}
