using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Pivot.Core.Images;
using Pivot.Core.Teams;

namespace Pivot.App.Controls;

/// <summary>
/// A background in the team's colour (or, for a game, the away colour from the left into the home colour at the right).
/// It is one opaque picture drawn in memory (<see cref="SurfacePixels"/>), complete from its first frame: no live acrylic,
/// whose effect warms up and drops out as pages and cards come and go. That is what keeps it from flashing. Nor should a
/// page zoom it: rescaled on every frame, its grain shimmers.
/// Stretched over a whole page that small picture looks soft and grainy, so with <see cref="Sharp"/> a finer one is drawn
/// off the UI thread and laid over it when ready; the small one stays underneath, so nothing is ever blank.
/// <see cref="Radius"/> rounds the corners for use inside a card. On a page, place it as the first child of the root
/// Grid, spanning every row and column.
/// </summary>
public sealed partial class TeamSurfaceLayer : Grid
{
    // The picture is stretched to fit; a slow gradient needs no more detail than this.
    private const int PixelWidth = 480;
    private const int PixelHeight = 270;
    private const int MaxCached = 32; // half a megabyte each, and the graphics card keeps a second copy

    // UI thread only. Shared by every layer, so a card and the page it opens reuse one picture.
    private static readonly LruCache<object, ImageBrush> Cache = new(MaxCached);

    /// <summary>The Team colours switch on the Settings page. Off, every layer is empty and the plain card or page shows.</summary>
    public static bool Allowed { get; set; } = true;

    // A fine picture has half the screen's own pixels each way, which looks no different and costs a quarter. They take
    // several megabytes each, so only the latest few are kept, newest last: enough for going back.
    private const int MaxSharp = 3;
    private const int MaxSharpWidth = 1920, MaxSharpHeight = 1200;
    private static readonly List<(object Key, int Width, int Height, ImageBrush Brush)> SharpCache = [];

    private readonly Rectangle _picture = new() { IsHitTestVisible = false };
    private readonly Rectangle _fine = new() { IsHitTestVisible = false };
    private DispatcherTimer? _resized;
    private (object Key, int Width, int Height)? _wanted;

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(TeamSurfaceLayer),
        new PropertyMetadata(0d, (d, e) =>
        {
            var picture = ((TeamSurfaceLayer)d)._picture;
            picture.RadiusX = picture.RadiusY = (double)e.NewValue;
            var fine = ((TeamSurfaceLayer)d)._fine;
            fine.RadiusX = fine.RadiusY = (double)e.NewValue;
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
        Children.Add(_fine);
        ActualThemeChanged += (_, _) => Render();
        Loaded += (_, _) => { Render(); Sharpen(); }; // the theme may only be known once it is in the tree
        Unloaded += (_, _) => { _resized?.Stop(); _wanted = null; };
        SizeChanged += OnSizeChanged;
    }

    /// <summary>Corner radius of the surface; 0 (square) by default.</summary>
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    /// <summary>For a surface that fills a page: also draws it at a size to match the screen.</summary>
    public bool Sharp { get; set; }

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
        // By what it looks like: another season in the same colours keeps the picture.
        var spec = kind == Kind.None ? null : Spec(dark);
        object key = spec is null ? "" : $"{spec.Diagonal} {spec.Tint} {spec.TintOpacity} {string.Join(' ', spec.Stops)}";
        if (key.Equals(_drawn)) return;
        _drawn = key;
        _picture.Fill = kind == Kind.None ? null : Picture(key, dark);
        _fine.Fill = null; // of the colours before
        _wanted = null;
        Sharpen();
    }

    /// <summary>While the window is being resized the picture stretches; it is drawn again once the size settles.</summary>
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!Sharp) return;
        if (_fine.Fill is null && _wanted is null)
        {
            Sharpen();
            return;
        }
        if (_resized is null)
        {
            _resized = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _resized.Tick += (_, _) => { _resized.Stop(); Sharpen(); };
        }
        _resized.Stop();
        _resized.Start();
    }

    private async void Sharpen()
    {
        if (!Sharp || _picture.Fill is null || _drawn is not { } key || !IsLoaded || XamlRoot is null || ActualWidth < 1 || ActualHeight < 1) return;
        var scale = XamlRoot.RasterizationScale / 2;
        var width = Math.Clamp((int)Math.Ceiling(ActualWidth * scale), 1, MaxSharpWidth);
        var height = Math.Clamp((int)Math.Ceiling(ActualHeight * scale), 1, MaxSharpHeight);
        var wanted = (key, width, height);
        if (wanted.Equals(_wanted)) return; // drawn, or being drawn
        _wanted = wanted;
        var at = SharpCache.FindIndex(x => x.Key.Equals(key) && (x.Width, x.Height) == (width, height));
        if (at >= 0)
        {
            var kept = SharpCache[at];
            SharpCache.RemoveAt(at);
            SharpCache.Add(kept);
            _fine.Fill = kept.Brush;
            return;
        }
        try
        {
            var spec = Spec(ActualTheme == ElementTheme.Dark);
            var pixels = await Task.Run(() => SurfacePixels.Render(spec, width, height));
            if (!wanted.Equals(_wanted)) return; // another team, theme or size since, or the page has gone
            var brush = Brush(pixels, width, height);
            if (SharpCache.Count >= MaxSharp) SharpCache.RemoveAt(0);
            SharpCache.Add((key, width, height, brush));
            _fine.Fill = brush;
            Motion.Fade(_fine, 250); // its grain differs from the small picture's, so a straight swap can be seen
        }
        catch (Exception)
        {
            // Too little memory, say: the small picture underneath does.
            if (wanted.Equals(_wanted)) _wanted = null;
        }
    }

    private SurfaceSpec Spec(bool dark) => _kind switch
    {
        Kind.Game => TeamSurface.ForGame(_firstId, _secondId, _season, dark),
        Kind.Day => TeamSurface.ForDay(_firstId, _season, dark),
        _ => TeamSurface.ForTeam(_firstId, _season, dark),
    };

    private static ImageBrush Brush(byte[] pixels, int width, int height)
    {
        var bitmap = new WriteableBitmap(width, height);
        using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(pixels);
        bitmap.Invalidate();
        return new ImageBrush { ImageSource = bitmap, Stretch = Stretch.Fill };
    }

    private ImageBrush Picture(object key, bool dark)
    {
        if (Cache.TryGet(key, out var cached)) return cached;
        var brush = Brush(SurfacePixels.Render(Spec(dark), PixelWidth, PixelHeight), PixelWidth, PixelHeight);
        Cache.Set(key, brush); // layers on screen keep their own brush
        return brush;
    }
}
