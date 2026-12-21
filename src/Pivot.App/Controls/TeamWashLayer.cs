using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Pivot.Core.Teams;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Pivot.App.Controls;

/// <summary>
/// A page background: a gradient of the team's colour (or, on a game page, the away colour from the left and the home
/// colour from the right). Place it as the first child of the page's root Grid, spanning every row and column.
/// With transparency effects off, or without Mica, a flat tint at half the strength replaces the gradient.
/// </summary>
public sealed class TeamWashLayer : Grid
{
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

    public TeamWashLayer()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition());
        SetColumn(_right, 1);
        ActualThemeChanged += (_, _) => Render();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>A wash for one team in a season.</summary>
    public void SetTeam(int teamId, string season)
    {
        (_kind, _teamId, _season) = (Kind.Team, teamId, season ?? "");
        Render();
    }

    /// <summary>A wash for a game: away on the left, home on the right.</summary>
    public void SetGame(int homeId, int awayId, string season)
    {
        (_kind, _homeId, _awayId, _season) = (Kind.Game, homeId, awayId, season ?? "");
        Render();
    }

    /// <summary>No wash.</summary>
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

    private void UpdateTransparency()
    {
        var settings = _settings ?? new UISettings();
        _transparency = settings.AdvancedEffectsEnabled && MicaController.IsSupported();
    }

    private void Render()
    {
        Background = null;
        Children.Clear();
        if (_kind == Kind.None) return;

        var dark = ActualTheme == ElementTheme.Dark;
        if (_kind == Kind.Team)
        {
            var stops = TeamWash.ForTeam(_teamId, _season, dark);
            Background = _transparency ? Gradient(stops, new Point(0, 0), new Point(1, 1)) : Flat(stops[0]);
            return;
        }

        var game = TeamWash.ForGame(_homeId, _awayId, _season, dark);
        if (_transparency)
        {
            Background = Gradient(game, new Point(0, 0), new Point(1, 0));
        }
        else
        {
            _left.Fill = Flat(game[0]);
            _right.Fill = Flat(game[3]);
            Children.Add(_left);
            Children.Add(_right);
        }
    }

    private static LinearGradientBrush Gradient(IReadOnlyList<WashStop> stops, Point start, Point end)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var s in stops)
            brush.GradientStops.Add(new GradientStop { Offset = s.Offset, Color = ToColor(s.Color, s.Alpha) });
        return brush;
    }

    /// <summary>The stop's colour at half its opacity.</summary>
    private static SolidColorBrush Flat(WashStop stop) => new(ToColor(stop.Color, stop.Alpha / 2));

    private static Color ToColor(Rgb c, double alpha) =>
        Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B);
}
