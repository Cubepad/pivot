using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core;
using Pivot.Core.Data;
using Pivot.Core.SeasonFeeds;

namespace Pivot.App.Controls;

/// <summary>A five-man group, formatted for display.</summary>
public sealed record LineupItem(LineupRow Row)
{
    public string Minutes => Row.Line.Minutes.ToString("0", CultureInfo.CurrentCulture);
    public string Off => Row.Line.Off.ToString("0.0", CultureInfo.InvariantCulture);
    public string Def => Row.Line.Def.ToString("0.0", CultureInfo.InvariantCulture);
    public string GamesTip => $"{Minutes} minutes in {Row.Line.Games} {(Row.Line.Games == 1 ? "game" : "games")}";
    public string Spoken => $"{string.Join(", ", Row.Players.Select(p => p.Name))}: {GamesTip}, offensive rating {Off}, defensive rating {Def}, net rating {TeamLineups.Signed(Row.Line.Net)}";
}

/// <summary>A player's row under "On and off the court".</summary>
public sealed record OnOffItem(OnOffRow Row)
{
    public string Minutes => Row.Line.OnMinutes.ToString("0", CultureInfo.CurrentCulture);
    public string On => TeamLineups.Signed(Row.Line.On);
    public string Off => TeamLineups.Signed(Row.Line.Off);
    public string Tip => $"With {Row.Player.Name}: {Rating(Row.Line.OnOff)} scored, {Rating(Row.Line.OnDef)} allowed\nWithout: {Rating(Row.Line.OffOff)} scored, {Rating(Row.Line.OffDef)} allowed";
    public string Spoken => $"{Row.Player.Name}, {Minutes} minutes: {On} on the court, {Off} off it, a difference of {TeamLineups.Signed(Row.Line.Swing)}";
    private static string Rating(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>A team's five-man groups in one season, and how it does with each player on the court and off it.</summary>
public sealed partial class LineupsView : UserControl
{
    private const int FirstGroups = 8, MostGroups = 30;

    private readonly SeasonFeedService _service;
    private readonly Func<PivotDb> _openDb;
    private readonly Navigator _navigator;
    private int _team, _version;
    private string _season = "";
    private IReadOnlyList<string> _types = [];
    private TeamLineups? _shown;
    private bool _started, _filling, _all;

    public LineupsView()
    {
        var services = ((App)Application.Current).Services;
        _service = services.GetRequiredService<SeasonFeedService>();
        _openDb = services.GetRequiredService<Func<PivotDb>>();
        _navigator = services.GetRequiredService<Navigator>();
        InitializeComponent();
        _filling = true;
        TypeBar.SelectedItem = RegularItem;
        OrderBox.SelectedIndex = 0;
        _filling = false;
    }

    /// <summary>What was picked, for Back to restore.</summary>
    public sealed record Picks(bool Playoffs, int Order, bool All);

    public Picks Picked
    {
        get => new(TypeBar.SelectedItem == PlayoffsItem, OrderBox.SelectedIndex, _all);
        set
        {
            _filling = true;
            TypeBar.SelectedItem = value.Playoffs ? PlayoffsItem : RegularItem;
            OrderBox.SelectedIndex = value.Order;
            _all = value.All;
            _filling = false;
        }
    }

    private string Type => TypeBar.SelectedItem == PlayoffsItem && _types.Contains(SeasonTypes.Playoffs) ? SeasonTypes.Playoffs : SeasonTypes.Regular;

    /// <summary>The team and season the page shows. Loads at once when the tab has been looked at.</summary>
    /// <param name="types">The season types the team has finished games in.</param>
    public void SetTeam(int id, string season, IEnumerable<string> types)
    {
        var played = types.Distinct().Order(StringComparer.Ordinal).ToList();
        if ((_team, _season) == (id, season) && _types.SequenceEqual(played)) return;
        if ((_team, _season) != (id, season)) _shown = null;
        (_team, _season, _types) = (id, season, played);
        _version++;
        TypeBar.Visibility = played.Contains(SeasonTypes.Playoffs) && SeasonFeedService.Has(SeasonFeed.Lineups, season) ? Visibility.Visible : Visibility.Collapsed;
        if (_started) _ = Load();
    }

    /// <summary>Loads the first time the tab is looked at, and looks for newer figures each later time.</summary>
    public void Start()
    {
        _started = true;
        if (_team != 0) _ = Load();
    }

    private async Task Load()
    {
        var version = ++_version;
        var (team, season, type) = (_team, _season, Type);
        if (!SeasonFeedService.Has(SeasonFeed.Lineups, season))
        {
            Show(null, "NBA.com has lineups from 2007-08 on.");
            return;
        }
        if (!_types.Contains(type))
        {
            Show(null, "No games this season yet.");
            return;
        }
        TeamLineups Read()
        {
            using var db = _openDb();
            return TeamLineups.Read(db, team, season, type);
        }
        try
        {
            var stored = await Task.Run(Read);
            if (version != _version) return;
            if (stored.IsEmpty) Show(null, "Getting the lineups from NBA.com…", busy: true);
            else Show(stored, "");
            var got = await Task.WhenAll(_service.EnsureAsync(SeasonFeed.Lineups, season, type, team), _service.EnsureAsync(SeasonFeed.OnOff, season, type, team));
            var now = await Task.Run(Read);
            if (version != _version) return;
            if (now.IsEmpty) Show(null, got.Any(g => g) ? "NBA.com has no lineups for this season yet." : "Couldn't get the lineups from NBA.com. Open the tab again to retry.");
            else if (!Same(now, stored)) Show(now, "");
        }
        catch (Exception ex)
        {
            if (version == _version && _shown is null) Show(null, $"Couldn't show the lineups: {ex.Message}");
        }
    }

    private static bool Same(TeamLineups a, TeamLineups b) =>
        a.OnOff.SequenceEqual(b.OnOff) && a.Lineups.Count == b.Lineups.Count
        && a.Lineups.Zip(b.Lineups).All(p => p.First.Names == p.Second.Names && p.First.Line with { Players = p.Second.Line.Players } == p.Second.Line);

    private void Show(TeamLineups? lineups, string note, bool busy = false)
    {
        _shown = lineups;
        Busy.IsActive = busy;
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Note.Text = note;
        Found.Visibility = lineups is null ? Visibility.Collapsed : Visibility.Visible;
        if (lineups is null) return;
        Players.ItemsSource = lineups.OnOff.Select(o => new OnOffItem(o)).ToList();
        ShowGroups();
    }

    private void ShowGroups()
    {
        if (_shown is not { } s) return;
        var order = (LineupOrder)Math.Max(0, OrderBox.SelectedIndex);
        var rows = s.In(order);
        var most = Math.Min(rows.Count, MostGroups);
        Groups.ItemsSource = rows.Take(_all ? most : FirstGroups).Select(r => new LineupItem(r)).ToList();
        GroupsNote.Text = order == LineupOrder.MostUsed ? "Those with the most minutes together" : $"By net rating, among groups with at least {s.Least} minutes together";
        MoreButton.Visibility = most > FirstGroups ? Visibility.Visible : Visibility.Collapsed;
        MoreButton.Content = _all ? "Show fewer" : $"Show {most}";
    }

    private void TypeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_filling && _started && _team != 0) _ = Load();
    }

    private void OrderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling) ShowGroups();
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        _all = !_all;
        ShowGroups();
    }

    private void Player_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int id }) _navigator.Go("Player", id);
    }
}
