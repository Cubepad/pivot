using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.App.Controls;
using Pivot.Core;
using Pivot.Core.Games;
using Pivot.Core.Layout;
using Pivot.Core.Shots;
using Pivot.Core.Stats;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>
/// One player's game in a small window of its own, on top of other windows unless unpinned. The chart is as big as fits above the
/// stats, and leaves when the window is too low for it. <see cref="MiniPlayers"/> opens, fills and closes it.
/// </summary>
public sealed partial class MiniPlayerWindow : Window
{
    private const double StartWidth = 420, StartHeight = 660, LeastWidth = 400, LeastHeight = 250;
    private const double BarHeight = 48, PeriodsHeight = 44;
    // The chart's key, totals, line of text and the gaps around them; the court's height for its width; the lowest court worth showing.
    private const double AroundCourt = 128, CourtShape = 0.745, LeastCourt = 110;

    private static readonly string[] Labels = ["PTS", "REB", "AST", "STL", "BLK", "TOV", "MIN", "FG", "3PT", "FT", "+/\u2212", "PF"];

    private readonly TextBlock[] _values = new TextBlock[Labels.Length];
    private readonly AppSettings _settings;
    private readonly WindowMica? _mica;
    private IReadOnlyList<Shot>? _drawn;
    private int _drawnPeriod;
    private GameShots? _shots;
    private bool _hasCharts = true, _filling;

    public int PlayerId { get; }

    public MiniPlayerWindow(int playerId, string name, AppSettings settings)
    {
        PlayerId = playerId;
        _settings = settings;
        InitializeComponent();
        Title = $"{name} \u2013 Pivot";
        NameText.Text = Photo.DisplayName = name;
        Photo.PlayerId = playerId;
        BuildStats();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            (presenter.PreferredMinimumWidth, presenter.PreferredMinimumHeight) = (Pixels(LeastWidth), Pixels(LeastHeight));
        }
        ToolTipService.SetToolTip(Pin, "Stays on top of other windows");

        _mica = WindowMica.For(this);
        ApplyTheme();
        settings.PropertyChanged += OnSettingChanged;
        Accent.Repainted += ShowMica; // the main window gives the brushes their colour, and this one only its Mica
        Closed += (_, _) =>
        {
            settings.PropertyChanged -= OnSettingChanged;
            Accent.Repainted -= ShowMica;
            _mica?.Dispose();
        };
        Root.ActualThemeChanged += (_, _) => { UpdateCaption(); ShowMica(); };
        Root.Loaded += (_, _) => { UpdateCaption(); ShowMica(); };
    }

    // ---- Window ----

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    private int Pixels(double size) => (int)Math.Round(size * GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0);

    /// <summary>In the bottom right corner of the screen <paramref name="near"/> is on, or beside the ones already there.</summary>
    public void ShowNear(AppWindow near, IEnumerable<MiniPlayerWindow> others)
    {
        var area = DisplayArea.GetFromWindowId(near.Id, DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.Move(new(area.X, area.Y)); // onto that screen first, so its scaling counts
        var taken = others.Where(w => w.Visible).Select(w => new Place(w.AppWindow.Position.X, w.AppWindow.Position.Y, w.AppWindow.Size.Width, w.AppWindow.Size.Height)).ToList();
        var place = MiniPlaces.Next(new(area.X, area.Y, area.Width, area.Height), Pixels(StartWidth), Pixels(_hasCharts ? StartHeight : LeastHeight), Pixels(8), Pixels(32), taken);
        AppWindow.MoveAndResize(new(place.X, place.Y, place.Width, place.Height));
        Activate();
    }

    public void BringBack()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        var on = Pin.IsChecked == true;
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = on;
        PinFill.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(Pin, on ? "Stays on top of other windows" : "Keep on top of other windows");
    }

    private void OnSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.Theme)) ApplyTheme();
    }

    private void ApplyTheme() => Root.RequestedTheme = MainWindow.ThemeOf(_settings);

    private void ShowMica() => _mica?.Show(Root.ActualTheme == ElementTheme.Dark);

    private void UpdateCaption()
    {
        MainWindow.ColorCaption(AppWindow.TitleBar, Root.ActualTheme == ElementTheme.Dark);
        if (Root.XamlRoot is { RasterizationScale: > 0 and var scale } && AppWindow.TitleBar.RightInset > 0)
            CaptionColumn.Width = new GridLength(AppWindow.TitleBar.RightInset / scale);
    }

    // ---- Content ----

    private void BuildStats()
    {
        const int columns = 6;
        for (var c = 0; c < columns; c++) Stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < Labels.Length / columns; r++) Stats.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < Labels.Length; i++)
        {
            var value = _values[i] = new TextBlock
            {
                Text = StatFormat.Missing, Style = (Style)Application.Current.Resources["StatNumberTextStyle"], HorizontalAlignment = HorizontalAlignment.Center,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            };
            var label = new TextBlock { Text = Labels[i], FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Style = CourtChart.Themed("TextBlock", "Foreground", "TextFillColorSecondaryBrush") };
            var cell = new StackPanel { Children = { value, label } };
            Grid.SetColumn(cell, i % columns);
            Grid.SetRow(cell, i / columns);
            Stats.Children.Add(cell);
        }
    }

    /// <summary>Takes over the game as it is now.</summary>
    /// <param name="hasCharts">False for a season from before NBA.com's shot charts.</param>
    public void Show(GameViewModel game, GameShots shots, bool hasCharts)
    {
        if (game.Game is { } g) Surface.SetGame(g.HomeTeamId, g.AwayTeamId, g.Season);
        // The last part of the page's line is the clock, or "Final/OT".
        ScoreText.Text = $"{game.HeaderText} \u00b7 {game.SubText.Split(" \u00b7 ")[^1]}";
        // Between two answers a player can be missing: the last stats stay.
        if (game.Teams.SelectMany(t => t.Starters.Concat(t.Bench)).FirstOrDefault(r => r.PlayerId == PlayerId) is { } row)
        {
            string[] values = [StatFormat.Count(row.Pts), StatFormat.Count(row.Reb), StatFormat.Count(row.Ast), StatFormat.Count(row.Stl), StatFormat.Count(row.Blk), StatFormat.Count(row.Tov),
                row.Min, row.Fg, row.Fg3, row.Ft, row.PlusMinus, StatFormat.Count(row.Pf)];
            for (var i = 0; i < values.Length; i++) _values[i].Text = values[i];
            Badge.Score = row.Score ?? double.NaN;
            TrueShooting.Text = StatFormat.Format("TS%", row.Ts, StatView.PerGame);
        }
        Note.Text = game.LiveNote;
        Note.Visibility = game.LiveNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        (_shots, _hasCharts) = (shots, hasCharts);
        FillPeriods(shots.Chart);
        Draw();
        Fit();
    }

    private void FillPeriods(ShotChart? chart)
    {
        var count = Math.Max(4, chart?.Shots.Select(s => (int)s.Period).DefaultIfEmpty(0).Max() ?? 0) + 1;
        if (Periods.Items.Count == count) return;
        _filling = true;
        var picked = Period;
        Periods.Items.Clear();
        for (var p = 0; p < count; p++) Periods.Items.Add(new SelectorBarItem { Text = p == 0 ? "Full game" : Clock.PeriodLabel(p), Tag = p });
        Periods.SelectedItem = Periods.Items[Math.Min(picked, count - 1)];
        _filling = false;
    }

    private int Period => Periods.SelectedItem?.Tag as int? ?? 0;

    private void Periods_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_filling) Draw();
    }

    private void Draw()
    {
        var chart = _shots?.Chart;
        var empty = chart is not { Shots.Count: > 0 };
        Court.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        ChartNote.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ChartNote.Text = _shots is { Note.Length: > 0 } ? _shots.Note : "Getting the shots\u2026";
        if (empty) return;
        var period = Period;
        var shots = chart!.Shots.Where(s => s.PlayerId == PlayerId && (period == 0 || s.Period == period)).ToList();
        if (_drawn is not null && _drawnPeriod == period && _drawn.SequenceEqual(shots)) return; // keeps the shot that is pointed at
        (_drawn, _drawnPeriod) = (shots, period);
        Court.Show(chart with { Shots = shots }, every: true, NameText.Text + (period == 0 ? "" : $", {Clock.PeriodLabel(period)}"));
    }

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) => Fit();

    private void Fit()
    {
        var court = Root.ActualHeight - BarHeight - PeriodsHeight - StatsPanel.ActualHeight - AroundCourt;
        var show = _hasCharts && court >= LeastCourt;
        PeriodScroll.Visibility = ChartArea.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) Court.MaxWidth = court / CourtShape;
    }
}
