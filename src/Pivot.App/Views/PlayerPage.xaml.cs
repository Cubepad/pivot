using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Pivot.Core.Data;
using Pivot.Core.Scores;
using Pivot.Core.Stats;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>A career table row, formatted for display.</summary>
public sealed record CareerItem(string Season, string Teams, string Games, string Pts, string Reb, string Ast,
    string FgPct, string Fg3Pct, string FtPct, string TsPct, string RtsPct, string AutomationName, double Score)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

/// <summary>One "this season" tile: a stat's name and its formatted per-game value.</summary>
public sealed record SeasonTile(string Label, string Value);

/// <summary>A game log row, formatted for display. Clicking it opens <see cref="GameId"/>.</summary>
public sealed record GameLogItem(string Date, string Matchup, string Result, string Min, string Pts, string Reb, string Ast,
    string PlusMinus, string AutomationName, string GameId, double Score)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

public sealed partial class PlayerPage : Page, IPageState
{
    private readonly CompareViewModel _compare;
    private readonly Navigator _navigator;
    private bool _syncingSeasons;
    private readonly ScrollRestore _scroll;

    public PlayerViewModel ViewModel { get; }

    public PlayerPage()
    {
        var services = ((App)Application.Current).Services;
        // Transient and owned by this page, so the subscription below dies with it.
        ViewModel = services.GetRequiredService<PlayerViewModel>();
        _compare = services.GetRequiredService<CompareViewModel>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        _scroll = new ScrollRestore(() => PageScroll);
        Tabs.SelectedItem = OverviewTab; // not IsSelected in the XAML: the bar re-applies that on load, over a restored tab
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += (_, _) => _scroll.TryApply(); // the load is synchronous: the content is there and now has a layout
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        try
        {
            ViewModel.Load(e.Parameter is int id ? id : 0);
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "Couldn't load the player";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
        RenderAll();
    }

    /// <summary>The tab and the game log's season; the player is the parameter.</summary>
    private sealed record State(string? Tab, string LogSeason, double Scroll);

    public object? SaveState() => new State(Tabs.SelectedItem?.Name, ViewModel.LogSeason, _scroll.Offset);

    /// <summary>Called after OnNavigatedTo, whose load is synchronous, so the season list is already there.</summary>
    public void RestoreState(object state)
    {
        if (state is not State s) return;
        if (Tabs.Items.FirstOrDefault(i => i.Name == s.Tab) is { } tab) Tabs.SelectedItem = tab;
        ShowTab(); // the bar raises its change later when it isn't loaded yet, which must not cancel the scroll below
        _scroll.Request(s.Scroll); // applied on Loaded, after the game log below has been rebuilt
        if (s.LogSeason == ViewModel.LogSeason || !ViewModel.LogSeasons.Contains(s.LogSeason)) return;
        try { ViewModel.LogSeason = s.LogSeason; } // rebuilds the game log, which renders through PropertyChanged
        catch (Exception ex)
        {
            ErrorBar.Title = "Couldn't show the game log";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
        RenderSeasonPicker();
    }

    // ---- x:Bind helpers ----

    public Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public string CompareLabel(string name) => $"Compare {name}";

    // ---- View model → UI ----

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.Bio):
            case nameof(PlayerViewModel.AgeText):
            case nameof(PlayerViewModel.Team):
                RenderHeader();
                break;
            case nameof(PlayerViewModel.IsFavourite):
                RenderStar();
                break;
            case nameof(PlayerViewModel.GameLog):
                RenderGameLog();
                break;
            case nameof(PlayerViewModel.RecentGames):
                RenderRecent();
                break;
            case nameof(PlayerViewModel.CurrentRts): // the league averages arrived after the page was shown
                RenderSeason();
                break;
            case nameof(PlayerViewModel.Career):
                RenderCareer();
                break;
        }
    }

    private void RenderAll()
    {
        RenderHeader();
        RenderStar();
        RenderSeason();
        RenderCareer();
        RenderSeasonPicker();
        RenderGameLog();
        RenderRecent();
    }

    private void RenderHeader()
    {
        var bio = ViewModel.Bio;
        var rows = new List<SeasonTile>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) rows.Add(new SeasonTile(label, value));
        }
        Add("Team", ViewModel.Team);
        Add("Position", bio?.Position);
        Add("Height", HeightText(bio?.Height));
        // "Age 41" or "Born 1978": the first word is the label.
        if (ViewModel.AgeText.Split(' ', 2) is [var label, var value]) Add(label, value);
        Add("Draft", Draft(bio));
        ScorePanel.Visibility = Visible(ViewModel.Score != null);
        if (ViewModel.Score is { } score)
        {
            SeasonBadge.Score = score.Average;
            BestBadge.Score = score.Best;
            SeasonScoreText.Text = $"{score.Season} average · {score.Games} {(score.Games == 1 ? "game" : "games")}";
        }
        DetailsRepeater.ItemsSource = rows;
        DetailsCard.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>"6-9" → "6′9″"; anything else as given.</summary>
    private static string? HeightText(string? height)
    {
        if (string.IsNullOrWhiteSpace(height)) return null;
        var m = Regex.Match(height, @"^(\d+)-(\d+)$");
        return m.Success ? $"{m.Groups[1].Value}′{m.Groups[2].Value}″" : height;
    }

    private static string? Draft(PlayerBio? bio)
    {
        if (bio?.DraftYear is not { } year) return null;
        if (bio.DraftRound is { } round && bio.DraftNumber is { } pick) return $"{year}, round {round}, pick {pick}";
        return $"{year}";
    }

    private void RenderSeason()
    {
        var season = ViewModel.CurrentSeasonId;
        var totals = ViewModel.CurrentSeason;
        SeasonTitle.Text = totals == null
            ? $"{season} regular season"
            : $"{season} regular season · {totals.Games} {(totals.Games == 1 ? "game" : "games")}";
        NoSeasonText.Visibility = Visible(totals == null);
        TilesRepeater.Visibility = Collapsed(totals == null);
        TilesRepeater.ItemsSource = new List<SeasonTile>
        {
            new("Points", StatFormat.Format("PTS", totals?.Value("PTS", StatView.PerGame), StatView.PerGame)),
            new("Rebounds", StatFormat.Format("REB", totals?.Value("REB", StatView.PerGame), StatView.PerGame)),
            new("Assists", StatFormat.Format("AST", totals?.Value("AST", StatView.PerGame), StatView.PerGame)),
            new("TS%", StatFormat.Format("TS%", totals?.TsPct, StatView.PerGame)),
            new("rTS%", StatFormat.Format("rTS%", ViewModel.CurrentRts, StatView.PerGame)),
        };
    }

    private void RenderCareer()
    {
        var items = ViewModel.Career.Select(r =>
        {
            string F(string key, double? v) => StatFormat.Format(key, v, StatView.PerGame);
            var item = new CareerItem(r.Season, r.Teams, r.Games.ToString(CultureInfo.InvariantCulture),
                F("PTS", r.Pts), F("REB", r.Reb), F("AST", r.Ast), F("FG%", r.FgPct), F("3P%", r.Fg3Pct), F("FT%", r.FtPct), F("TS%", r.TsPct), F("rTS%", r.RtsPct), "", r.Score ?? double.NaN);
            return item with
            {
                AutomationName = $"{item.Season}, {item.Teams}: {item.Games} games, {PerformanceScore.SpokenAverage(r.Score)}, {item.Pts} points, {item.Reb} rebounds, {item.Ast} assists, " +
                    $"FG {item.FgPct}, 3P {item.Fg3Pct}, FT {item.FtPct}, TS {item.TsPct}, relative TS {item.RtsPct}",
            };
        }).ToList();
        CareerList.ItemsSource = items;
        CareerScroll.Visibility = Collapsed(items.Count == 0);
        NoCareerText.Visibility = Visible(items.Count == 0 && !ViewModel.NotFound);
    }

    private void RenderSeasonPicker()
    {
        _syncingSeasons = true;
        try
        {
            LogSeasonBox.ItemsSource = ViewModel.LogSeasons;
            LogSeasonBox.SelectedItem = ViewModel.LogSeasons.Contains(ViewModel.LogSeason) ? ViewModel.LogSeason : null;
            LogSeasonBox.Visibility = Collapsed(ViewModel.LogSeasons.Count == 0);
        }
        finally { _syncingSeasons = false; }
    }

    private static List<GameLogItem> LogItems(IEnumerable<GameLogRow> rows) =>
        rows.Select(g =>
        {
            var date = g.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
            var min = StatFormat.Format("MIN", g.Min, StatView.Totals);
            var pm = PlusMinus(g.PlusMinus);
            var result = g.Result == "W" ? "win" : "loss";
            return new GameLogItem(date, g.Matchup, g.Result, min,
                g.Pts.ToString(CultureInfo.InvariantCulture), g.Reb.ToString(CultureInfo.InvariantCulture),
                g.Ast.ToString(CultureInfo.InvariantCulture), pm,
                $"{date}, {g.Matchup}, {result}: {PerformanceScore.Spoken(g.Score)}, {min} minutes, {g.Pts} points, {g.Reb} rebounds, {g.Ast} assists, plus-minus {pm}",
                g.GameId, g.Score ?? double.NaN);
        }).ToList();

    private void RenderRecent()
    {
        var items = LogItems(ViewModel.RecentGames);
        RecentTitle.Text = items.Count == 1 ? "Latest game" : $"Latest {items.Count} games";
        RecentList.ItemsSource = items;
        RecentCard.Visibility = Visible(items.Count > 0);
    }

    private void RenderGameLog()
    {
        var items = LogItems(ViewModel.GameLog);
        LogList.ItemsSource = items;
        LogList.Visibility = Collapsed(items.Count == 0);
        NoLogText.Visibility = Visible(items.Count == 0 && !ViewModel.NotFound);
    }

    private static string PlusMinus(int v) => v switch
    {
        > 0 => "+" + v.ToString(CultureInfo.InvariantCulture),
        < 0 => "−" + (-v).ToString(CultureInfo.InvariantCulture),
        _ => "0",
    };

    // ---- UI → view model ----

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (LogPanel == null || !ShowTab()) return; // still loading the XAML, or that tab is showing already
        _scroll.Cancel();
        PageScroll.ChangeView(null, 0, null, true); // each tab starts at its top
        if (IsLoaded) Controls.Motion.Enter(new FrameworkElement[] { OverviewPanel, CareerPanel, LogPanel }.First(p => p.Visibility == Visibility.Visible));
    }

    /// <summary>Shows the selected tab's panel; false when it was showing already.</summary>
    private bool ShowTab()
    {
        FrameworkElement panel = Tabs.SelectedItem == CareerTab ? CareerPanel : Tabs.SelectedItem == LogTab ? LogPanel : OverviewPanel;
        if (panel.Visibility == Visibility.Visible) return false;
        foreach (var p in new FrameworkElement[] { OverviewPanel, CareerPanel, LogPanel }) p.Visibility = Visible(p == panel);
        return true;
    }

    private void LogSeasonBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSeasons || LogSeasonBox.SelectedItem is not string season) return;
        _scroll.Cancel();
        try { ViewModel.LogSeason = season; }
        catch (Exception ex)
        {
            ErrorBar.Title = "Couldn't show the game log";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    /// <summary>The career list fills the viewport; its MinWidth makes the viewer scroll when the viewport is narrower.</summary>
    private void CareerScroll_SizeChanged(object sender, SizeChangedEventArgs e) => CareerList.Width = e.NewSize.Width;

    private void LogList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is GameLogItem { GameId.Length: > 0 } game) _navigator.Go("Game", game.GameId);
    }

    /// <summary>The score sits in the middle of the header while there is room beside the name, and on a line of its own when there isn't.</summary>
    private void Header_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 1040;
        NameColumn.Width = narrow ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        ScoreColumn.Width = narrow ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        ScorePanel.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Grid.SetRow(ScorePanel, narrow ? 1 : 0);
        Grid.SetColumn(ScorePanel, narrow ? 0 : 2);
        Grid.SetColumnSpan(ScorePanel, narrow ? 4 : 1);
    }

    private void RenderStar()
    {
        var favourite = ViewModel.IsFavourite;
        StarOutline.Visibility = Collapsed(favourite);
        StarFilled.Visibility = Visible(favourite);
        var label = favourite ? "Remove from favourites" : "Add to favourites";
        ToolTipService.SetToolTip(StarButton, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(StarButton, label);
    }

    private void StarButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.ToggleFavourite();
            Controls.Motion.Pop(StarIcon);
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "Couldn't change favourites";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // False when Compare is full or already has this player: going there is still what was asked for.
            _compare.AddPlayer(ViewModel.PlayerId);
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "Couldn't add the player to Compare";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
            return;
        }
        _navigator.Go("Compare");
    }
}
