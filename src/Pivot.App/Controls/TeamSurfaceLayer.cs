using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Pivot.Core.Teams;

namespace Pivot.App.Controls;

/// <summary>
/// A background in the team's colour (or, for a game, the away colour from the left into the home colour at the right).
/// It is one opaque picture drawn in memory (<see cref="SurfacePixels"/>), complete from its first frame: no live acrylic,
/// whose effect warms up and drops out as pages and cards come and go, and no fade. That is what keeps it from flashing.
/// <see cref="Radius"/> rounds the corners for use inside a card. On a page, place it as the first child of the root
/// Grid, spanning every row and column.
/// </summary>
public sealed partial class TeamSurfaceLayer : Grid
{
    // The picture is stretched to fit; a slow gradient needs no more detail than this.
    private const int PixelWidth = 480;
    private const int PixelHeight = 270;
    private const int MaxCached = 64;

    // UI thread only. Shared by every layer, so a card and the page it opens reuse one picture.
    private static readonly Dictionary<object, ImageBrush> Cache = new();

    /// <summary>The Team colours switch on the Settings page. Off, every layer is empty and the plain card or page shows.</summary>
    public static bool Allowed { get; set; } = true;

    private readonly Rectangle _picture = new() { IsHitTestVisible = false };

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(TeamSurfaceLayer),
        new PropertyMetadata(0d, (d, e) =>
        {
            var picture = ((TeamSurfaceLayer)d)._picture;
            picture.RadiusX = picture.RadiusY = (double)e.NewValue;
        }));

    private enum Kind { None, Team, Day, Game }
    private Kind _kind;
    private int _firstId, _secondId; // the team; or the home then the away team
    private string _season = "";
    private object? _drawn;

    public TeamSurfaceLayer()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        Children.Add(_picture);
        ActualThemeChanged += (_, _) => Render();
        Loaded += (_, _) => Render(); // the theme may only be known once it is in the tree
    }

    /// <summary>Corner radius of the surface; 0 (square) by default.</summary>
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    /// <summary>A surface for one team in a season.</summary>
    public void SetTeam(int teamId, string season) => Set(Kind.Team, teamId, 0, season);

    /// <summary>A surface for a day on the team calendar: the opponent's colour, nearly even.</summary>
    public void SetDay(int teamId, string season) => Set(Kind.Day, teamId, 0, season);

    /// <summary>A surface for a game: away on the left, home on the right.</summary>
    public void SetGame(int homeId, int awayId, string season) => Set(Kind.Game, homeId, awayId, season);

    /// <summary>No surface.</summary>
    public void Clear() => Set(Kind.None, 0, 0, "");

    private void Set(Kind kind, int firstId, int secondId, string? season)
    {
        (_kind, _firstId, _secondId, _season) = (kind, firstId, secondId, season ?? "");
        Render();
    }

    private void Render()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        var kind = Allowed ? _kind : Kind.None;
        object key = (kind, _firstId, _secondId, _season, dark);
        if (key.Equals(_drawn)) return;
        _drawn = key;
        _picture.Fill = kind == Kind.None ? null : Picture(key, dark);
    }

    private ImageBrush Picture(object key, bool dark)
    {
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var spec = _kind switch
        {
            Kind.Game => TeamSurface.ForGame(_firstId, _secondId, _season, dark),
            Kind.Day => TeamSurface.ForDay(_firstId, _season, dark),
            _ => TeamSurface.ForTeam(_firstId, _season, dark),
        };
        var bitmap = new WriteableBitmap(PixelWidth, PixelHeight);
        using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(SurfacePixels.Render(spec, PixelWidth, PixelHeight));
        bitmap.Invalidate();
        var brush = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.Fill };
        if (Cache.Count >= MaxCached) Cache.Clear(); // layers on screen keep their own brush
        Cache[key] = brush;
        return brush;
    }
}
