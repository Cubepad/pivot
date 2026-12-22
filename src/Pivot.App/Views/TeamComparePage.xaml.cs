using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.App.Controls;
using Pivot.Core.Compare;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;
using Windows.UI.Text;

namespace Pivot.App.Views;

/// <summary>A stat row of the team compare; the better value is bold (<see cref="WeightA"/>, <see cref="WeightB"/>).</summary>
public sealed record TeamCompareRowItem(string Label, string ValueA, string RankA, string ValueB, string RankB,
    FontWeight WeightA, FontWeight WeightB, string AutomationName)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

/// <summary>A game between the two teams. Clicking it opens <see cref="GameId"/>.</summary>
public sealed record TeamH2HItem(string GameId, string Date, string Matchup, string Tag, Visibility TagVisibility, string Score,
    string AutomationName)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

public sealed partial class TeamComparePage : Page
{
    [Flags]
    private enum Parts { None = 0, State = 1, Header = 2, Stats = 4, Trend = 8, Games = 16, All = 31 }

    private readonly ShellViewModel _shell;
    private readonly Navigator _navigator;
    private TeamPair? _pair;
    private Parts _dirty;
    private bool _renderQueued;

    public TeamCompareViewModel ViewModel { get; }

    public TeamComparePage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so the subscription below dies with it.
        ViewModel = services.GetRequiredService<TeamCompareViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The page's own event, so it dies with the page. The theme has changed by the time it fires.
        ActualThemeChanged += (_, _) => RenderAccents();

        // The shell outlives this page: listen for finished syncs only while loaded.
        Loaded += (_, _) =>
        {
            _shell.SyncCompleted -= OnSyncCompleted; // Loaded can repeat without an Unloaded in between
            _shell.SyncCompleted += OnSyncCompleted;
        };
        Unloaded += (_, _) => _shell.SyncCompleted -= OnSyncCompleted;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // A new page per navigation, and Navigator won't re-navigate to the same TeamPair, so each arrival loads it.
        _pair = e.Parameter as TeamPair;
        Load();
        RenderAll();
    }

    private void Load()
    {
        if (_pair == null)
        {
            ShowError("Couldn't load this comparison", new ArgumentException("No teams to compare."));
            return;
        }
        try { ViewModel.Load(_pair); }
        catch (Exception ex) { ShowError("Couldn't load this comparison", ex); }
    }

    /// <summary>Raised on the UI thread (ShellViewModel dispatches it).</summary>
    private void OnSyncCompleted(object? sender, EventArgs e) => Load();

    // ---- View model → UI ----

    /// <summary>A load applies several properties in one go; collect them and render each part once, after the batch.</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var part = e.PropertyName switch
        {
            nameof(TeamCompareViewModel.Loading) or nameof(TeamCompareViewModel.Message) => Parts.State,
            nameof(TeamCompareViewModel.TitleA) or nameof(TeamCompareViewModel.TitleB) => Parts.Header | Parts.Stats,
            nameof(TeamCompareViewModel.Rows) => Parts.Stats,
            nameof(TeamCompareViewModel.Trend) => Parts.Header | Parts.Trend | Parts.Stats, // the column headers and header logos use the series names
            nameof(TeamCompareViewModel.Games) or nameof(TeamCompareViewModel.HeadToHeadText) => Parts.Games,
            _ => Parts.None,
        };
        if (part == Parts.None) return;
        _dirty |= part;
        if (_renderQueued) return;
        _renderQueued = DispatcherQueue.TryEnqueue(Flush);
        if (!_renderQueued) Flush();
    }

    private void Flush()
    {
        _renderQueued = false;
        var dirty = _dirty;
        _dirty = Parts.None;
        Render(dirty);
    }

    private void RenderAll()
    {
        _dirty = Parts.None;
        Render(Parts.All);
    }

    private void Render(Parts parts)
    {
        if (parts.HasFlag(Parts.State)) RenderState();
        if (parts.HasFlag(Parts.Header)) RenderHeader();
        if (parts.HasFlag(Parts.Stats)) RenderStats();
        if (parts.HasFlag(Parts.Trend)) RenderTrend();
        if (parts.HasFlag(Parts.Games)) RenderGames();
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private bool HasData => ViewModel.TitleA.Length > 0 && ViewModel.TitleB.Length > 0;

    private void RenderState()
    {
        var message = ViewModel.Message;
        if (!string.IsNullOrEmpty(message))
        {
            ErrorBar.Title = message;
            ErrorBar.Message = "";
            ErrorBar.IsOpen = true;
        }
        else if (ViewModel.Loading)
        {
            ErrorBar.IsOpen = false; // a new load clears an earlier failure
        }

        var loading = ViewModel.Loading;
        LoadingPanel.Visibility = Visible(loading);
        ContentScroll.Visibility = Visible(HasData || loading);
        ContentScroll.Opacity = loading ? 0.35 : 1;
        ContentScroll.IsHitTestVisible = !loading;
    }

    private void RenderHeader()
    {
        var a = ViewModel.TitleA;
        var b = ViewModel.TitleB;
        TitleAText.Text = a;
        TitleBText.Text = b;
        AutomationProperties.SetName(TitleALink, $"{a}, team page");
        AutomationProperties.SetName(TitleBLink, $"{b}, team page");
        TitleALink.Visibility = Visible(a.Length > 0);
        TitleBLink.Visibility = Visible(b.Length > 0);
        VsText.Visibility = Visible(HasData);
        SeasonText.Text = HasData && _pair != null ? $"· {_pair.Season}" : "";
        RenderAccents();
        RenderState(); // the content's visibility depends on whether there are titles
    }

    private void RenderAccents()
    {
        var show = HasData && _pair != null;
        AccentA.Visibility = Visible(show);
        AccentB.Visibility = Visible(show);
        LogoA.Visibility = Visible(show);
        LogoB.Visibility = Visible(show);
        if (!show) return;
        AccentA.Background = TeamBrushes.Visible(_pair!.TeamA, _pair.Season, ActualTheme);
        AccentB.Background = TeamBrushes.Visible(_pair.TeamB, _pair.Season, ActualTheme);
        TrendChart.Colors = TeamBrushes.ForCompare(new[] { (_pair.TeamA, _pair.Season), (_pair.TeamB, _pair.Season) }, ActualTheme);
        var (abbrA, abbrB) = ColumnNames();
        LogoA.TeamId = _pair.TeamA;
        LogoA.Season = _pair.Season;
        LogoA.Abbreviation = abbrA;
        LogoB.TeamId = _pair.TeamB;
        LogoB.Season = _pair.Season;
        LogoB.Abbreviation = abbrB;
    }

    /// <summary>Short column names: the series names are the abbreviations; the titles stand in without them.</summary>
    private (string A, string B) ColumnNames()
    {
        var trend = ViewModel.Trend;
        var a = trend.Count > 0 && trend[0].Name.Length > 0 ? trend[0].Name : ViewModel.TitleA;
        var b = trend.Count > 1 && trend[1].Name.Length > 0 ? trend[1].Name : ViewModel.TitleB;
        return (a, b);
    }

    private void RenderStats()
    {
        var (nameA, nameB) = ColumnNames();
        ValueAHeader.Text = nameA;
        ValueBHeader.Text = nameB;
        StatsList.ItemsSource = ViewModel.Rows.Select(r =>
        {
            var betterA = r.Better < 0 ? ", better" : "";
            var betterB = r.Better > 0 ? ", better" : "";
            return new TeamCompareRowItem(r.Label, r.ValueA, r.RankA, r.ValueB, r.RankB,
                r.Better < 0 ? FontWeights.Bold : FontWeights.Normal,
                r.Better > 0 ? FontWeights.Bold : FontWeights.Normal,
                $"{r.Label}: {nameA} {r.ValueA}, rank {r.RankA}{betterA}; {nameB} {r.ValueB}, rank {r.RankB}{betterB}");
        }).ToList();
    }

    private void RenderTrend()
    {
        // Shown as 0–100: the chart prints values as they are, and ".63" ticks read badly.
        var series = ViewModel.Trend
            .Select(s => new Series(s.PlayerId, s.Name, s.Points.Select(p => (X: p.X, Y: p.Y * 100)).ToList()))
            .ToList();
        var any = series.Any(s => s.Points.Count > 0);
        TrendChart.Series = any ? series : null;
        TrendChart.Visibility = Visible(any);
        NoTrendText.Visibility = Visible(!any && HasData);
    }

    private void RenderGames()
    {
        HeadToHeadText.Text = ViewModel.HeadToHeadText;
        var items = ViewModel.Games.Select(g =>
        {
            var date = g.Date.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);
            var tag = g.SeasonType switch { "Playoffs" => "Playoffs", "PlayIn" => "Play-In", Pivot.Core.SeasonTypes.Cup => "NBA Cup", _ => "" };
            var automation = $"{date}, {g.Matchup.Replace(" @ ", " at ")}, {g.Score}" + (tag.Length > 0 ? $", {tag}" : "");
            return new TeamH2HItem(g.GameId, date, g.Matchup, tag, Visible(tag.Length > 0), g.Score, automation);
        }).ToList();
        GamesList.ItemsSource = items;
        GamesList.Visibility = Visible(items.Count > 0);
    }

    // ---- UI → navigation ----

    private void TitleALink_Click(object sender, RoutedEventArgs e)
    {
        if (_pair != null) _navigator.Go("Team", new TeamRef(_pair.TeamA, _pair.Season));
    }

    private void TitleBLink_Click(object sender, RoutedEventArgs e)
    {
        if (_pair != null) _navigator.Go("Team", new TeamRef(_pair.TeamB, _pair.Season));
    }

    private void GamesList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TeamH2HItem { GameId.Length: > 0 } game) _navigator.Go("Game", game.GameId);
    }

    private void ShowError(string title, Exception ex)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = ex.Message;
        ErrorBar.IsOpen = true;
    }
}
