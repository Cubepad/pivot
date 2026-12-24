using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Pivot.Core;
using Pivot.Core.Shots;

namespace Pivot.App.Controls;

/// <summary>A player's shot chart for a season, with their shooting from each zone beside the league's.</summary>
public sealed partial class PlayerShots : UserControl
{
    private readonly ShotChartService _service;
    private int _player, _version;
    private string _name = "";
    private IReadOnlyList<(string Season, string Type)> _played = [];
    private ShotChart? _chart;
    private bool _filling, _started;

    public PlayerShots()
    {
        _service = ((App)Application.Current).Services.GetRequiredService<ShotChartService>();
        InitializeComponent();
        TypeBar.SelectedItem = RegularItem;
        LookBar.SelectedItem = SpotsItem;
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
        (_player, _name, _started, _chart) = (id, name, false, null);
        _version++;
        _played = played.Where(p => ShotChartService.Has(p.Season)).Distinct().OrderByDescending(p => p.Season, StringComparer.Ordinal).ToList();
        FillSeasons("");
    }

    /// <summary>Loads the chart the first time the tab is looked at.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        _ = Load();
    }

    private void FillSeasons(string wanted)
    {
        var type = Playoffs ? SeasonTypes.Playoffs : SeasonTypes.Regular;
        var seasons = _played.Where(p => p.Type == type).Select(p => p.Season).ToList();
        _filling = true;
        ShotSeasonBox.ItemsSource = seasons;
        ShotSeasonBox.SelectedItem = seasons.Contains(wanted) ? wanted : seasons.FirstOrDefault();
        ShotSeasonBox.IsEnabled = seasons.Count > 0;
        _filling = false;
    }

    private async Task Load()
    {
        var version = ++_version;
        _chart = null;
        Found.Visibility = Visibility.Collapsed;
        Say("");
        if (ShotSeasonBox.SelectedItem is not string season)
        {
            Busy.IsActive = false;
            Say(Playoffs && _played.Count > 0 ? "No playoff games since 1996-97, when shot locations start."
                : "NBA.com has shot locations from 1996-97 on, and there are no games from then.");
            return;
        }
        Busy.IsActive = true;
        var chart = await _service.GetPlayerAsync(_player, season, Playoffs ? SeasonTypes.Playoffs : SeasonTypes.Regular, CancellationToken.None);
        if (version != _version) return;
        Busy.IsActive = false;
        if (chart is null)
        {
            Say("Couldn't get the shots from NBA.com. Check your connection, then pick the season again.");
            return;
        }
        _chart = chart;
        Say(chart.Missing > 0 ? $"NBA.com hasn't listed {(chart.Missing == 1 ? "1 shot" : $"{chart.Missing} shots")} yet." : "");
        Render();
    }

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
        Chart.Show(chart, Every, $"{_name}'s shots, {ShotSeasonBox.SelectedItem}");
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
