using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Pivot.Core.Teams;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Pivot.App.Controls;

/// <summary>
/// A page background: a gradient of the team's colour (or, on a game page, the away colour from the left and the home
/// colour from the right) under an in-app acrylic layer whose blur and grain hide gradient banding. With transparency
/// effects off the solid fallbacks show instead: a game gets one rectangle that is the away colour on its left half and
/// the home colour on its right (hard-edged, so it can't band). <see cref="Radius"/> rounds the rectangles' corners for
/// use inside a card. Place it as the first child of the page's root Grid, spanning every row and column.
/// </summary>
public sealed class TeamSurfaceLayer : Grid
{
    private readonly Rectangle _gradient = new() { IsHitTestVisible = false };
    private readonly Rectangle _cover = new() { IsHitTestVisible = false };

    // Kept in a field: the event only keeps firing while the instance is alive.
    private UISettings? _settings;
    private DispatcherQueue? _queue;
    private bool _transparency = true;

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(TeamSurfaceLayer), new PropertyMetadata(0d, (d, _) => ((TeamSurfaceLayer)d).ApplyRadius()));

    private int _homeId, _awayId, _teamId;
    private string _season = "";
    private enum Kind { None, Team, Game }
    private Kind _kind;
    private object? _drawn; // what is on screen now, so repeat calls with the same inputs don't rebuild the brushes
    private object? _shownTeams; // whose colours are showing; a new team fades in
    private Storyboard? _fade;
    private AcrylicBrush? _acrylic;
    private LinearGradientBrush? _solidHalves;
    private object? _structure; // (game, transparency): what the children were built for
    private bool _loaded;
    private bool _shownSinceLoaded; // set once teams have been shown while loaded; cleared on Unloaded

    // One shared instance: creating UISettings on every fade is wasteful.
    private static readonly UISettings Settings = new();

    /// <summary>How long a newly shown team surface takes to fade in.</summary>
    private static readonly TimeSpan FadeIn = TimeSpan.FromMilliseconds(300);

    public TeamSurfaceLayer()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition());
        SetColumnSpan(_gradient, 2);
        ActualThemeChanged += (_, _) => Render();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>Corner radius of the surface's rectangles; 0 (square) by default.</summary>
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    private void ApplyRadius()
    {
        foreach (var r in new[] { _gradient, _cover }) r.RadiusX = r.RadiusY = Radius;
    }

    /// <summary>A surface for one team in a season.</summary>
    public void SetTeam(int teamId, string season)
    {
        (_kind, _teamId, _season) = (Kind.Team, teamId, season ?? "");
        Render();
    }

    /// <summary>A surface for a game: away on the left, home on the right.</summary>
    public void SetGame(int homeId, int awayId, string season)
    {
        (_kind, _homeId, _awayId, _season) = (Kind.Game, homeId, awayId, season ?? "");
        Render();
    }

    /// <summary>No surface.</summary>
    public void Clear()
    {
        _kind = Kind.None;
        Render();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _queue = DispatcherQueue;
        _settings ??= Settings;
        _settings.AdvancedEffectsEnabledChanged -= OnEffectsChanged; // Loaded can repeat without an Unloaded in between
        _settings.AdvancedEffectsEnabledChanged += OnEffectsChanged;
        UpdateTransparency();
        _loaded = true;
        Render();
        // Teams set before Loaded have already faded in; teams set later are this layer's first and fade too.
        if (_kind != Kind.None) _shownSinceLoaded = true;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        _shownSinceLoaded = false;
        if (_settings != null) _settings.AdvancedEffectsEnabledChanged -= OnEffectsChanged;
    }

    // Raised off the UI thread.
    private void OnEffectsChanged(UISettings sender, object args) =>
        _queue?.TryEnqueue(() =>
        {
            UpdateTransparency();
            Render();
        });

    private void UpdateTransparency() => _transparency = (_settings ?? Settings).AdvancedEffectsEnabled;

    private void Render()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        object key = (_kind, _teamId, _homeId, _awayId, _season, dark, _transparency);
        if (key.Equals(_drawn)) return;
        _drawn = key;

        if (_kind == Kind.None)
        {
            Children.Clear();
            _structure = null;
            _shownTeams = null;
            return;
        }
        // Fade only when the layer is first shown: its first teams after it loaded, or while it isn't loaded yet.
        // A layer already on screen (a recycled card, a team change in place) swaps instantly.
        object teams = (_kind, _teamId, _homeId, _awayId);
        var newTeams = !teams.Equals(_shownTeams);
        _shownTeams = teams;
        var fade = newTeams && !_shownSinceLoaded;
        if (_loaded) _shownSinceLoaded = true;

        var game = _kind == Kind.Game;
        var spec = game
            ? TeamSurface.ForGame(_homeId, _awayId, _season, dark)
            : TeamSurface.ForTeam(_teamId, _season, dark);

        // Same structure: update the brushes in place, so a repaint never swaps in a cold acrylic brush.
        object structure = (game, _transparency);
        var rebuild = !structure.Equals(_structure);
        if (rebuild)
        {
            Children.Clear();
            _acrylic = null;
            _solidHalves = null;
            _structure = structure;
        }

        // The fallback is opaque, so the gradient under it is only drawn while acrylic can show it.
        if (_transparency)
        {
            UpdateGradient(spec.Stops, new Point(0, 0), game ? new Point(1, 0) : new Point(1, 1));
            if (rebuild) Children.Add(_gradient);
        }

        if (game && !_transparency)
        {
            // No acrylic to blend: one rectangle of two solid halves (away left, home right), so nothing to band or seam.
            var away = ToColor(spec.Fallbacks[0], 1);
            var home = ToColor(spec.Fallbacks[1], 1);
            if (_solidHalves == null)
            {
                _solidHalves = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
                foreach (var (offset, c) in new[] { (0d, away), (0.5, away), (0.5, home), (1d, home) })
                    _solidHalves.GradientStops.Add(new GradientStop { Offset = offset, Color = c });
                _cover.Fill = _solidHalves;
            }
            else
            {
                _solidHalves.GradientStops[0].Color = away;
                _solidHalves.GradientStops[1].Color = away;
                _solidHalves.GradientStops[2].Color = home;
                _solidHalves.GradientStops[3].Color = home;
            }
        }
        else
        {
            if (_acrylic == null)
            {
                _acrylic = new AcrylicBrush();
                _cover.Fill = _acrylic;
            }
            ApplyAcrylic(_acrylic, spec, spec.Fallbacks[0]);
        }
        if (rebuild)
        {
            // One rectangle across both columns, so blur and noise have no seam at the midline.
            SetColumnSpan(_cover, 2);
            Children.Add(_cover);
        }

        if (fade) FadeInNow();
        else if (newTeams)
        {
            _fade?.Stop();
            Opacity = 1;
        }
    }

    /// <summary>
    /// Starts the surface transparent and fades it in, so a page arrives without its colours popping in and without
    /// acrylic's first frames (drawn before its effect is ready) showing. Skipped when animations are turned off.
    /// </summary>
    private void FadeInNow()
    {
        _fade?.Stop();
        if (!Settings.AnimationsEnabled)
        {
            Opacity = 1;
            return;
        }
        Opacity = 0;
        var animation = new DoubleAnimation
        {
            To = 1,
            Duration = new Duration(FadeIn),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(animation, this);
        Storyboard.SetTargetProperty(animation, nameof(Opacity));
        _fade = new Storyboard();
        _fade.Children.Add(animation);
        _fade.Begin();
    }

    private void ApplyAcrylic(AcrylicBrush brush, SurfaceSpec spec, Rgb fallback)
    {
        brush.TintColor = ToColor(spec.Tint, 1);
        brush.TintOpacity = spec.TintOpacity;
        // With transparency on, the fallback shows only for acrylic's first frames, before its effect is ready: the
        // theme's base colour keeps those frames neutral instead of flashing a solid team colour. With transparency off
        // the fallback is all there is, so it carries the team colour.
        brush.FallbackColor = _transparency ? ToColor(spec.Tint, 1) : ToColor(fallback, 1);
        brush.AlwaysUseFallback = !_transparency;
    }

    private void UpdateGradient(IReadOnlyList<WashStop> stops, Point start, Point end)
    {
        var brush = _gradient.Fill as LinearGradientBrush;
        if (brush == null)
        {
            brush = new LinearGradientBrush();
            _gradient.Fill = brush;
        }
        brush.StartPoint = start;
        brush.EndPoint = end;
        if (brush.GradientStops.Count != stops.Count)
        {
            brush.GradientStops.Clear();
            foreach (var s in stops) brush.GradientStops.Add(new GradientStop());
        }
        for (var i = 0; i < stops.Count; i++)
        {
            brush.GradientStops[i].Offset = stops[i].Offset;
            brush.GradientStops[i].Color = ToColor(stops[i].Color, stops[i].Alpha);
        }
    }

    private static Color ToColor(Rgb c, double alpha) =>
        Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B);
}
