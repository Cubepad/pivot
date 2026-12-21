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
/// colour from the right) under an in-app acrylic layer whose blur and grain hide gradient banding. A game gets two
/// half-width acrylic layers so each half falls back to its own solid colour. With transparency effects off the solid
/// fallbacks show instead. Place it as the first child of the page's root Grid, spanning every row and column.
/// </summary>
public sealed class TeamSurfaceLayer : Grid
{
    private readonly Rectangle _gradient = new() { IsHitTestVisible = false };
    private readonly Rectangle _left = new() { IsHitTestVisible = false };
    private readonly Rectangle _right = new() { IsHitTestVisible = false };

    // Kept in a field: the event only keeps firing while the instance is alive.
    private UISettings? _settings;
    private DispatcherQueue? _queue;
    private bool _transparency = true;

    private int _homeId, _awayId, _teamId;
    private string _season = "";
    private enum Kind { None, Team, Game }
    private Kind _kind;
    private object? _drawn; // what is on screen now, so repeat calls with the same inputs don't rebuild the brushes
    private object? _shownTeams; // whose colours are showing; a new team fades in
    private Storyboard? _fade;

    /// <summary>How long a newly shown team surface takes to fade in.</summary>
    private static readonly TimeSpan FadeIn = TimeSpan.FromMilliseconds(300);

    public TeamSurfaceLayer()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition());
        SetColumnSpan(_gradient, 2);
        SetColumn(_right, 1);
        ActualThemeChanged += (_, _) => Render();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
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
        _settings ??= new UISettings();
        _settings.AdvancedEffectsEnabledChanged -= OnEffectsChanged; // Loaded can repeat without an Unloaded in between
        _settings.AdvancedEffectsEnabledChanged += OnEffectsChanged;
        UpdateTransparency();
        Render();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_settings != null) _settings.AdvancedEffectsEnabledChanged -= OnEffectsChanged;
    }

    // Raised off the UI thread.
    private void OnEffectsChanged(UISettings sender, object args) =>
        _queue?.TryEnqueue(() =>
        {
            UpdateTransparency();
            Render();
        });

    private void UpdateTransparency() => _transparency = (_settings ?? new UISettings()).AdvancedEffectsEnabled;

    private void Render()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        object key = (_kind, _teamId, _homeId, _awayId, _season, dark, _transparency);
        if (key.Equals(_drawn)) return;
        _drawn = key;

        Children.Clear();
        if (_kind == Kind.None)
        {
            _shownTeams = null;
            return;
        }
        // Only a change of team fades in; a theme, season or transparency change repaints in place.
        object teams = (_kind, _teamId, _homeId, _awayId);
        var newTeams = !teams.Equals(_shownTeams);
        _shownTeams = teams;

        var game = _kind == Kind.Game;
        var spec = game
            ? TeamSurface.ForGame(_homeId, _awayId, _season, dark)
            : TeamSurface.ForTeam(_teamId, _season, dark);

        // The fallback is opaque, so the gradient under it is only drawn while acrylic can show it.
        if (_transparency)
        {
            _gradient.Fill = Gradient(spec.Stops, new Point(0, 0), game ? new Point(1, 0) : new Point(1, 1));
            Children.Add(_gradient);
        }

        if (game && !_transparency)
        {
            // No acrylic to blend: two solid halves, one per team.
            _left.Fill = new SolidColorBrush(ToColor(spec.Fallbacks[0], 1));
            _right.Fill = new SolidColorBrush(ToColor(spec.Fallbacks[1], 1));
            SetColumnSpan(_left, 1);
            Children.Add(_left);
            Children.Add(_right);
        }
        else
        {
            // One acrylic layer across both columns, so blur and noise have no seam at the midline.
            _left.Fill = Acrylic(spec, spec.Fallbacks[0]);
            SetColumnSpan(_left, 2);
            Children.Add(_left);
        }
        if (newTeams) FadeInNow();
    }

    /// <summary>
    /// Starts the surface transparent and fades it in, so a page arrives without its colours popping in and without
    /// acrylic's first frames (drawn before its effect is ready) showing. Skipped when animations are turned off.
    /// </summary>
    private void FadeInNow()
    {
        _fade?.Stop();
        if (!new UISettings().AnimationsEnabled)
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

    private AcrylicBrush Acrylic(SurfaceSpec spec, Rgb fallback) => new()
    {
        TintColor = ToColor(spec.Tint, 1),
        TintOpacity = spec.TintOpacity,
        // With transparency on, the fallback shows only for acrylic's first frames, before its effect is ready: the
        // theme's base colour keeps those frames neutral instead of flashing a solid team colour. With transparency off
        // the fallback is all there is, so it carries the team colour.
        FallbackColor = _transparency ? ToColor(spec.Tint, 1) : ToColor(fallback, 1),
        AlwaysUseFallback = !_transparency,
    };

    private static LinearGradientBrush Gradient(IReadOnlyList<WashStop> stops, Point start, Point end)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var s in stops)
            brush.GradientStops.Add(new GradientStop { Offset = s.Offset, Color = ToColor(s.Color, s.Alpha) });
        return brush;
    }

    private static Color ToColor(Rgb c, double alpha) =>
        Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B);
}
