using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Pivot.Core.Shots;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Pivot.App.Controls;

/// <summary>
/// Shots on a half court with the hoop at the top. Either hexagons, as big as they are busy and coloured against the league, or every
/// shot, made and missed. Pointing at one describes it right beside it. The marks are a few shapes, however many shots there are.
/// </summary>
public sealed partial class CourtChart : UserControl
{
    // Tenths of a foot, as NBA.com has them, moved so that the court's top left corner is 0,0.
    private const double Wide = 500, High = 372.5, HoopX = 250, HoopY = 52.5;

    private const string Lines = "M0,372.5 V0 H500 V372.5 M170,0 V190 H330 V0 M190,190 A60,60 0 0 0 310,190 M210,40 V52.5 A40,40 0 0 0 290,52.5 V40 " +
        "M220,40 H280 M242.5,52.5 A7.5,7.5 0 1 1 257.5,52.5 A7.5,7.5 0 1 1 242.5,52.5 M30,0 V142 A237.5,237.5 0 0 0 470,142 V0";

    private readonly Canvas _court = new() { Width = Wide, Height = High, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _about = new() { Style = Themed("TextBlock", "Foreground", "TextFillColorSecondaryBrush"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _what = new() { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _when = new() { FontSize = 12, Style = Themed("TextBlock", "Foreground", "TextFillColorSecondaryBrush"), TextWrapping = TextWrapping.Wrap };
    private readonly Border _note = new() { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(10, 6, 10, 8), Visibility = Visibility.Collapsed, Style = (Style)XamlReader.Load(
        "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Border'><Setter Property='Background' Value='{ThemeResource SolidBackgroundFillColorQuarternaryBrush}'/>" +
        "<Setter Property='BorderBrush' Value='{ThemeResource SurfaceStrokeColorFlyoutBrush}'/></Style>") };
    private readonly Canvas _over = new() { IsHitTestVisible = false }; // over the court, but not scaled with it: holds the note
    private readonly StackPanel _totals = new() { Orientation = Orientation.Horizontal, Spacing = 24, HorizontalAlignment = HorizontalAlignment.Center };
    private IReadOnlyList<Shot> _shots = [];
    private IReadOnlyDictionary<ShotZone, ZoneCount> _league = new Dictionary<ShotZone, ZoneCount>();
    private IReadOnlyList<HotSpot> _spots = [];
    private IReadOnlyList<ZoneLine> _zones = [];
    private Func<int, string>? _name;
    private bool _every;
    private Ellipse? _ring;
    private Shot? _marked;

    public CourtChart()
    {
        IsTabStop = false;
        Content = new StackPanel { Spacing = 8, Children = { new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = _legend }, new Grid { Children = { new Viewbox { Stretch = Stretch.Uniform, MaxWidth = 580, Child = _court }, _over } }, _totals, _about } };
        _note.Child = new StackPanel { Children = { _what, _when } };
        _over.Children.Add(_note);
        _court.PointerMoved += (_, e) => Point(e.GetCurrentPoint(_court).Position);
        _court.Tapped += (_, e) =>
        {
            Point(e.GetPosition(_court));
            // A finger can't point first: its first tap says what the shot is, a second one opens the game.
            var chosen = e.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse || _pointed == _tapped;
            _tapped = _pointed;
            if (chosen && _pointed is { } shot && GameOf(shot) is not null) ShotOpened?.Invoke(this, shot);
        };
        _court.PointerExited += (_, _) => Unpoint();
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(Draw);
    }

    /// <summary>In a picture nobody can point at anything, so the line that says to is left out. Set before <see cref="Show"/>.</summary>
    public bool IsPicture { get; set; }

    /// <summary>The games of a chart of more than one: a shot then says when it was, and can be opened. Set before <see cref="Show"/>.</summary>
    public IReadOnlyDictionary<(int Game, int Team), ShotGame>? Games { get; set; }

    /// <summary>A shot whose game is among <see cref="Games"/> was clicked.</summary>
    public event EventHandler<Shot>? ShotOpened;

    private Shot? _pointed, _tapped;

    private ShotGame? GameOf(Shot shot) => Games?.GetValueOrDefault((shot.Game, shot.TeamId));

    /// <param name="every">Every shot rather than hot spots.</param>
    /// <param name="name">Who a player id is, for a chart of several players.</param>
    /// <param name="marked">One of the shots to point out: the others are drawn faintly.</param>
    public void Show(ShotChart chart, bool every, string label, Func<int, string>? name = null, Shot? marked = null)
    {
        (_shots, _league, _every, _name, _marked) = (chart.Shots, chart.League, every, name, marked);
        var (goals, threes) = ShotZones.Totals(_shots);
        _totals.Children.Clear();
        _totals.Visibility = _shots.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var (what, count) in new[] { ("FG", goals), ("3PT", threes) })
            _totals.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
            {
                new TextBlock { Text = what, Style = Themed("TextBlock", "Foreground", "TextFillColorSecondaryBrush") },
                new TextBlock { Text = count.Text, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
            } });
        _zones = ShotZones.Lines(_shots, _league);
        AutomationProperties.SetName(this, $"{label}: {goals.Made} of {goals.Tried} shots made, {threes.Made} of {threes.Tried} threes. " + string.Join(". ", _zones.Select(z =>
            $"{ShotZones.Name(z.Zone)}, {z.Shots.Made} of {z.Shots.Tried}")) + (marked is { } one ? ". Pointed out: " + About(one).Replace("\n", ", ") : ""));
        Draw();
    }

    // ---- Drawing ----

    private static string N(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private static Path Shape(string data) => (Path)XamlReader.Load($"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}' IsHitTestVisible='False'/>");

    /// <summary>Orange below the league, grey about the same, blue above: apart for every kind of colour blindness, and as in the scores.</summary>
    private SolidColorBrush Level(int level)
    {
        var dark = ActualTheme != ElementTheme.Light;
        var rgb = (level, dark) switch
        {
            (-2, true) => 0xE8702A, (-1, true) => 0xA8704D, (0, true) => 0x787878, (1, true) => 0x5580B0, (2, true) => 0x3B8FEF,
            (-2, _) => 0xC4500B, (-1, _) => 0xDDA07A, (0, _) => 0xB0B0B0, (1, _) => 0x86AEDB, _ => 0x1B66C2,
        };
        return new SolidColorBrush(Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }

    private static void Hexagon(StringBuilder path, double x, double y, double radius)
    {
        for (var i = 0; i < 6; i++)
        {
            var angle = Math.PI / 6 + i * Math.PI / 3;
            path.Append(i == 0 ? 'M' : 'L').Append(N(x + radius * Math.Cos(angle))).Append(',').Append(N(y + radius * Math.Sin(angle)));
        }
        path.Append('Z');
    }

    private void Draw()
    {
        _court.Children.Clear();
        _ring = null;
        if (_every) DrawShots();
        else DrawSpots();
        var lines = Shape(Lines);
        lines.Style = Themed("Path", "Stroke", "TextFillColorTertiaryBrush");
        lines.StrokeThickness = 1.5;
        _court.Children.Insert(0, lines);
        Legend();
        Unpoint();
    }

    private void DrawSpots()
    {
        _spots = HotSpots.From(_shots, _league);
        foreach (var level in _spots.GroupBy(s => s.Level))
        {
            var path = new StringBuilder();
            // The smallest still shows, and neighbours at full size keep a gap between them. A career has a shot or two from nearly everywhere.
            var least = _shots.Count > 5000 ? 1.8 : 2.5;
            foreach (var s in level) Hexagon(path, HoopX + s.X, HoopY + s.Y, Math.Max(least, s.Size * (HotSpots.Radius - 0.8)));
            var shape = Shape(path.ToString());
            shape.Fill = Level(level.Key);
            _court.Children.Add(shape);
        }
    }

    private void DrawShots()
    {
        var many = _shots.Count > 400;
        var crowded = _shots.Count > 2500;
        var (dot, cross) = crowded ? (2.0, 1.7) : many ? (3.0, 2.5) : (4.5, 4.0);
        var (made, missed) = (new StringBuilder(), new StringBuilder());
        var faint = _marked is null ? 1 : 0.3;
        foreach (var s in _shots.Where(s => s.Y <= HotSpots.Far))
        {
            if (s == _marked) continue;
            var (x, y) = (HoopX + s.X, HoopY + s.Y);
            if (s.Made) made.Append($"M{N(x - dot)},{N(y)}A{N(dot)},{N(dot)} 0 1 1 {N(x + dot)},{N(y)}A{N(dot)},{N(dot)} 0 1 1 {N(x - dot)},{N(y)}Z");
            else missed.Append($"M{N(x - cross)},{N(y - cross)}L{N(x + cross)},{N(y + cross)}M{N(x + cross)},{N(y - cross)}L{N(x - cross)},{N(y + cross)}");
        }
        if (missed.Length > 0)
        {
            var shape = Shape(missed.ToString());
            shape.Stroke = Level(-2);
            shape.StrokeThickness = crowded ? 0.8 : many ? 1 : 1.6;
            shape.Opacity = (many ? 0.7 : 1) * faint;
            _court.Children.Add(shape);
        }
        if (made.Length > 0)
        {
            var shape = Shape("F1 " + made); // dots that overlap don't cut holes in each other
            shape.Fill = Level(2);
            shape.Opacity = (many ? 0.8 : 1) * faint;
            _court.Children.Add(shape);
        }
        if (_marked is { } marked && marked.Y <= HotSpots.Far)
        {
            var (x, y) = (HoopX + marked.X, HoopY + marked.Y);
            var shape = Shape(marked.Made ? $"M{N(x - 6)},{N(y)}A6,6 0 1 1 {N(x + 6)},{N(y)}A6,6 0 1 1 {N(x - 6)},{N(y)}Z"
                : $"M{N(x - 5)},{N(y - 5)}L{N(x + 5)},{N(y + 5)}M{N(x + 5)},{N(y - 5)}L{N(x - 5)},{N(y + 5)}");
            if (marked.Made) shape.Fill = Level(2);
            else (shape.Stroke, shape.StrokeThickness) = (Level(-2), 2.5);
            _court.Children.Add(shape);
        }
    }

    // ---- Legend ----

    private void Legend()
    {
        _legend.Children.Clear();
        void Text(string text) => _legend.Children.Add(new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Style = Themed("TextBlock", "Foreground", "TextFillColorSecondaryBrush") });
        void Mark(string data, Action<Path> look)
        {
            var shape = Shape(data);
            look(shape);
            _legend.Children.Add(new Canvas { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, Children = { shape } });
        }
        if (_every)
        {
            Mark("M3,8A5,5 0 1 1 13,8A5,5 0 1 1 3,8Z", p => p.Fill = Level(2));
            Text("Made");
            Mark("M4,4L12,12M12,4L4,12", p => { p.Stroke = Level(-2); p.StrokeThickness = 2; });
            Text("Missed");
            return;
        }
        Text("Below the league");
        foreach (var level in new[] { -2, -1, 0, 1, 2 }) Mark(Hex(7), p => p.Fill = Level(level));
        Text("Above");
        _legend.Children.Add(new Border { Width = 12 });
        Text("Fewer shots");
        foreach (var size in new[] { 3.0, 5, 7 }) Mark(Hex(size), p => p.Style = Themed("Path", "Fill", "TextFillColorTertiaryBrush"));
        Text("More");
    }

    private static string Hex(double radius)
    {
        var path = new StringBuilder();
        Hexagon(path, 8, 8, radius);
        return path.ToString();
    }

    // ---- Pointing ----

    private void Point(Windows.Foundation.Point at)
    {
        var (x, y) = (at.X - HoopX, at.Y - HoopY);
        double Away(double px, double py) => Math.Sqrt((px - x) * (px - x) + (py - y) * (py - y));
        if (!_every)
        {
            if (_spots.Count == 0 || _spots.MinBy(s => Away(s.X, s.Y)) is not { } spot || Away(spot.X, spot.Y) > HotSpots.Radius) { Unpoint(); return; }
            Ring(spot.X, spot.Y, HotSpots.Radius + 1);
            var zone = _zones.First(z => z.Zone == spot.Zone);
            Tell(spot.X, spot.Y, $"{spot.Shots.Made} of {spot.Shots.Tried} from here\n{ShotZones.Name(zone.Zone)}: {zone.Shots.Pct:0.0%}" + (zone.League is { } league ? $", league {league:0.0%}" : ""));
            return;
        }
        var near = _shots.Where(s => s.Y <= HotSpots.Far).Select(s => (Shot: s, Far: Away(s.X, s.Y))).DefaultIfEmpty().MinBy(s => s.Far); // a career has tens of thousands
        if (near.Shot.Period == 0 || near.Far > 10) { Unpoint(); return; }
        var shot = near.Shot;
        Ring(shot.X, shot.Y, shot == _marked ? 12 : 8);
        if (_pointed == shot) return;
        _pointed = shot;
        Tell(shot.X, shot.Y, About(shot));
        ProtectedCursor = GameOf(shot) is null ? null : Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Hand);
    }

    /// <summary>Shows the two lines above a place on the court, or below it where there is no room above.</summary>
    private void Tell(double x, double y, string text)
    {
        var lines = text.Split('\n');
        (_what.Text, _when.Text) = (lines[0], lines[1]);
        _note.Visibility = Visibility.Visible;
        _note.MaxWidth = Math.Max(120, _over.ActualWidth);
        _note.Measure(new Windows.Foundation.Size(_note.MaxWidth, double.PositiveInfinity));
        var size = _note.DesiredSize;
        const double away = 18;
        var at = _court.TransformToVisual(_over).TransformPoint(new Windows.Foundation.Point(HoopX + x, HoopY + y));
        Canvas.SetLeft(_note, Math.Clamp(at.X - size.Width / 2, 0, Math.Max(0, _over.ActualWidth - size.Width)));
        Canvas.SetTop(_note, at.Y - away - size.Height >= 0 ? at.Y - away - size.Height : at.Y + away);
    }

    private string About(Shot shot)
    {
        var text = $"{(_name is null ? "" : _name(shot.PlayerId) + " ")}{(shot.Made ? "made" : "missed")} a {(shot.Three ? "3" : "2")} from {Math.Sqrt(shot.X * shot.X + shot.Y * shot.Y) / 10:0} ft"
            + $"\n{Core.Games.Clock.PeriodLabel(shot.Period)} {shot.Clock / 60}:{shot.Clock % 60:00}"
            + (GameOf(shot) is { } game ? $" \u00b7 {game.Versus} \u00b7 {game.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}" : "");
        return char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
    }

    private void Ring(double x, double y, double radius)
    {
        if (_ring is null) _court.Children.Add(_ring = new Ellipse { StrokeThickness = 2, IsHitTestVisible = false, Style = Themed("Ellipse", "Stroke", "TextFillColorPrimaryBrush") });
        _ring.Visibility = Visibility.Visible;
        _ring.Width = _ring.Height = 2 * radius;
        Canvas.SetLeft(_ring, HoopX + x - radius);
        Canvas.SetTop(_ring, HoopY + y - radius);
    }

    private void Unpoint()
    {
        if (_ring is not null) _ring.Visibility = Visibility.Collapsed;
        _note.Visibility = Visibility.Collapsed;
        if (_pointed is not null) ProtectedCursor = null;
        _pointed = null;
        _about.Visibility = IsPicture && _shots.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        _about.Text = _shots.Count == 0 ? "No shots" : _every ? Games is { Count: > 0 } ? "Point at a shot to see it, or click it to open its game" : "Point at a shot to see it" : "Point at a spot to see its shots";
        if (_marked is not { } marked) return;
        if (marked.Y <= HotSpots.Far) Ring(marked.X, marked.Y, 12);
        _about.Text = About(marked);
    }

    /// <summary>A style whose brush follows the element's own theme, which a brush read from code doesn't.</summary>
    internal static Style Themed(string type, string property, string brush) => (Style)XamlReader.Load(
        $"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='{type}'><Setter Property='{property}' Value='{{ThemeResource {brush}}}'/></Style>");
}
