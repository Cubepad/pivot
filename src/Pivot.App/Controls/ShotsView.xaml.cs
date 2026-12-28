using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Pivot.Core;
using Pivot.Core.Data;
using Pivot.Core.Shots;

namespace Pivot.App.Controls;

/// <summary>The shot chart of a player's season or career, or of a team's season, with the shooting from each zone beside the league's.</summary>
public sealed partial class ShotsView : UserControl
{
    /// <summary>The entry above a player's seasons.</summary>
    private const string Career = "Career";

    private readonly ShotChartService _service;
    private readonly Func<PivotDb> _openDb;
    private CancellationTokenSource? _cts;
    private int _player, _team, _version;
    private string _name = "", _season = "";
    private bool _older; // games from before there are shot locations
    private IReadOnlyDictionary<int, string> _names = new Dictionary<int, string>(); // who took a team's shots
    private IReadOnlyList<(string Season, string Type)> _played = [];
    private ShotChart? _chart;
    private bool _filling, _started;

    public ShotsView()
    {
        var services = ((App)Application.Current).Services;
        _service = services.GetRequiredService<ShotChartService>();
        _openDb = services.GetRequiredService<Func<PivotDb>>();
        InitializeComponent();
        TypeBar.SelectedItem = RegularItem;
        LookBar.SelectedItem = SpotsItem;
        ShareChart.Make = MakePicture;
        Unloaded += (_, _) => { if (!IsLoaded) _cts?.Cancel(); }; // a career still coming in stops with the page
    }

    /// <summary>What was picked, for Back to restore.</summary>
    public sealed record Picks(string Season, bool Playoffs, bool Every);

    public Picks Picked
    {
        get => new(ShotSeasonBox.SelectedItem as string ?? "", Playoffs, Every);
        set
        {
            TypeBar.SelectedItem = value.Playoffs ? PlayoffsItem : RegularItem;
            LookBar.SelectedItem = value.Every ? EveryItem : SpotsItem;
            FillSeasons(value.Season);
        }
    }

    private bool Playoffs => TypeBar.SelectedItem == PlayoffsItem;
    private bool Every => LookBar.SelectedItem == EveryItem;

    /// <param name="played">The seasons and season types the player has games in.</param>
    public void SetPlayer(int id, string name, IEnumerable<(string Season, string Type)> played)
    {
        (_player, _team, _name, _started, _chart) = (id, 0, name, false, null);
        _version++;
        var all = played.Distinct().ToList();
        _older = all.Any(p => !ShotChartService.Has(p.Season));
        _played = all.Where(p => ShotChartService.Has(p.Season)).OrderByDescending(p => p.Season, StringComparer.Ordinal).ToList();
        FillSeasons("");
    }

    /// <summary>A team's season, which the page has the picker for. Loads at once when a chart was showing.</summary>
    /// <param name="types">The season types the team has games in.</param>
    public void SetTeam(int id, string name, string season, IEnumerable<string> types)
    {
        var played = ShotChartService.Has(season) ? types.Distinct().Select(t => (season, t)).ToList() : [];
        if (_team == id && _season == season && _played.SequenceEqual(played)) return;
        (_player, _team, _name, _season, _played, _chart) = (0, id, name, season, played, null);
        _version++;
        ShotSeasonBox.Visibility = Visibility.Collapsed;
        FillSeasons(season);
        if (_started) _ = Load();
    }

    /// <summary>Loads the chart the first time the tab is looked at.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        if (_player != 0 || _team != 0) _ = Load();
    }

    private void FillSeasons(string wanted)
    {
        var type = Playoffs ? SeasonTypes.Playoffs : SeasonTypes.Regular;
        var seasons = _played.Where(p => p.Type == type).Select(p => p.Season).ToList();
        _filling = true;
        var latest = seasons.FirstOrDefault();
        if (_team == 0 && seasons.Count > 1) seasons.Insert(0, Career);
        ShotSeasonBox.ItemsSource = seasons;
        ShotSeasonBox.SelectedItem = seasons.Contains(wanted) ? wanted : latest;
        ShotSeasonBox.IsEnabled = seasons.Count > 0;
        _filling = false;
    }

    private async Task Load()
    {
        var version = ++_version;
        _cts?.Cancel();
        var ct = (_cts = new CancellationTokenSource()).Token;
        _chart = null;
        BusyText.Text = "";
        Found.Visibility = ShareChart.Visibility = Visibility.Collapsed;
        Say("");
        if (ShotSeasonBox.SelectedItem is not string season)
        {
            Busy.IsActive = false;
            Say(_team != 0 && ShotChartService.Has(_season) ? Playoffs ? "No playoff games this season." : "No games this season yet."
                : Playoffs && _played.Count > 0 ? "No playoff games since 1996-97, when shot locations start."
                : "NBA.com has shot locations from 1996-97 on, and there are no games from then.");
            return;
        }
        Busy.IsActive = true;
        var type = Playoffs ? SeasonTypes.Playoffs : SeasonTypes.Regular;
        var notes = new List<string>();
        ShotChart? chart;
        try
        {
            if (_team != 0)
            {
                chart = await _service.GetTeamAsync(_team, season, type, ct);
                if (chart is not null) _names = await Task.Run(() => NamesIn(chart), ct);
            }
            else if (season == Career)
            {
                var seasons = _played.Where(p => p.Type == type).Select(p => p.Season).ToList();
                var started = DateTime.UtcNow;
                var progress = new Progress<int>(done =>
                {
                    // Kept seasons are there at once: only a wait is worth a word.
                    if (version == _version && Busy.IsActive && DateTime.UtcNow - started > TimeSpan.FromMilliseconds(500))
                        BusyText.Text = $"{done} of {seasons.Count} seasons from NBA.com";
                });
                var career = await Task.Run(() => _service.GetCareerAsync(_player, seasons, type, progress, ct), ct);
                chart = career?.Shots;
                if (_older) notes.Add("From 1996-97 on, when shot locations start.");
                if (career is { Lacking.Count: > 0 and var lacking })
                    notes.Add($"Without {(lacking <= 3 ? string.Join(", ", career.Lacking) : $"{lacking} of the {seasons.Count} seasons")}, which NBA.com couldn't be reached for.");
            }
            else chart = await _service.GetPlayerAsync(_player, season, type, ct);
        }
        catch (OperationCanceledException) { return; }
        if (version != _version) return;
        // The chart is worth showing without its games, should they not be read.
        try { Chart.Games = chart is null ? null : await Task.Run(() => GamesIn(chart), ct); }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { App.Log(ex, "Reading the games of the shots failed"); }
        if (version != _version) return;
        BusyText.Text = "";
        Busy.IsActive = false;
        if (chart is null)
        {
            Say("Couldn't get the shots from NBA.com. Check your connection, then pick the season again.");
            return;
        }
        _chart = chart;
        if (chart.Missing > 0) notes.Add($"NBA.com hasn't listed {(chart.Missing == 1 ? "1 shot" : $"{chart.Missing:N0} shots")}{(season == Career ? "" : " yet")}.");
        Say(string.Join(" ", notes));
        Render();
    }

    private Dictionary<int, string> NamesIn(ShotChart chart)
    {
        using var db = _openDb();
        return chart.Shots.Select(s => s.PlayerId).Distinct().ToDictionary(id => id, id => db.GetPlayer(id)?.Name ?? "");
    }

    private IReadOnlyDictionary<(int Game, int Team), ShotGame> GamesIn(ShotChart chart)
    {
        using var db = _openDb();
        return ShotGames.Of(db, chart.Shots);
    }

    /// <summary>The shot's game, with the shot pointed out.</summary>
    private void Chart_ShotOpened(object? sender, Shot shot) =>
        ((App)Application.Current).Services.GetRequiredService<Navigator>().Go("Game", new GameShot(Shot.GameId(shot.Game), shot));

    private void Say(string note)
    {
        Note.Text = note;
        Note.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Render()
    {
        if (_chart is not { } chart) return;
        SpotsNote.Visibility = Every ? Visibility.Collapsed : Visibility.Visible;
        Found.Visibility = Visibility.Visible;
        ShareChart.Visibility = chart.Shots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SpotsNote.Text = "A spot's colour compares its shooting with the league's from the same zone" + (ShotSeasonBox.SelectedItem is Career ? " in the same seasons" : "")
            + $". Spots with few shots lean towards the {(_team != 0 ? "team" : "player")}'s own percentage for the zone.";
        Chart.Show(chart, Every, $"{_name}'s shots, {ShotSeasonBox.SelectedItem}", _team != 0 ? id => _names.GetValueOrDefault(id, "") : null);
        ZonesTitle.Text = $"{chart.Shots.Count.ToString("N0", CultureInfo.CurrentCulture)} shots by zone";
        Zones.Children.Clear();
        Zones.RowDefinitions.Clear();
        var number = 0;
        void Row(string[] cells, bool heading)
        {
            Zones.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < cells.Length; i++)
            {
                var text = new TextBlock { Text = cells[i], TextWrapping = i == 0 ? TextWrapping.Wrap : TextWrapping.NoWrap, HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right };
                if (heading || i == 4) text.Style = CourtChart.Themed("TextBlock", "Foreground", "TextFillColorSecondaryBrush");
                if (heading) text.FontSize = 12;
                Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
                Grid.SetRow(text, number);
                Grid.SetColumn(text, i);
                Zones.Children.Add(text);
            }
            number++;
        }
        Row(["Zone", "Share", "Made", "FG%", "League", "+/\u2212"], true);
        string Pct(double? v) => v is { } p ? (100 * p).ToString("0.0", CultureInfo.CurrentCulture) : "\u2014";
        foreach (var z in ShotZones.Lines(chart.Shots, chart.League))
            Row([ShotZones.Name(z.Zone), z.Share.ToString("0%", CultureInfo.CurrentCulture), $"{z.Shots.Made}/{z.Shots.Tried}", Pct(z.Shots.Pct), Pct(z.League),
                z.Edge is { } edge ? (100 * edge).ToString("+0.0;\u22120.0;0.0", CultureInfo.CurrentCulture) : "\u2014"], false);
        FitZones();
    }

    private void Zones_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width != e.PreviousSize.Width) FitZones();
    }

    /// <summary>In a narrow window the league's percentage makes way for the zones' names; the difference with it stays.</summary>
    private void FitZones()
    {
        var narrow = Zones.ActualWidth is > 0 and < 440;
        Zones.ColumnDefinitions[4].MinWidth = narrow ? 0 : 52;
        Zones.ColumnSpacing = narrow ? 6 : 12;
        foreach (var text in Zones.Children)
            if (Grid.GetColumn((FrameworkElement)text) == 4) text.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
    }

    private (Func<FrameworkElement>, string)? MakePicture()
    {
        if (_chart is not { Shots.Count: > 0 } chart || ShotSeasonBox.SelectedItem is not string picked) return null;
        // A player stands on the colour of the team they shot most for, in the latest of the seasons.
        var season = picked == Career ? _played.First(p => p.Type == (Playoffs ? SeasonTypes.Playoffs : SeasonTypes.Regular)).Season : picked;
        var team = _team != 0 ? _team : chart.Shots.GroupBy(s => s.TeamId).MaxBy(g => g.Count())!.Key;
        using var db = _openDb();
        var who = new ShareSubject(_player, _name, team, season, db.GetTeamSeason(team, season)?.Abbreviation ?? "");
        var about = $"Shots · {picked}{(picked == Career && _older ? " since 1996-97" : "")} · {(Playoffs ? "playoffs" : "regular season")}";
        var every = Every;
        return (() => SharePicture.Shots(who, about, chart, every), $"{_name} shots {picked}{(Playoffs ? " playoffs" : "")}");
    }

    private void ShotSeasonBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && _started) _ = Load();
    }

    private void TypeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_started) { FillSeasons(ShotSeasonBox.SelectedItem as string ?? ""); return; }
        FillSeasons(ShotSeasonBox.SelectedItem as string ?? "");
        _ = Load();
    }

    private void LookBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) => Render();
}
