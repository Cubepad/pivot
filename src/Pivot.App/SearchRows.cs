using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core;
using Pivot.Core.Data;
using Pivot.Core.Search;
using Pivot.Core.Teams;

namespace Pivot.App;

/// <summary>
/// A line in the search box's suggestion list. ListViewItem takes its screen-reader name from ToString(), so every row
/// reads as its text plus its kind ("Los Angeles Lakers, team").
/// </summary>
public abstract record SearchRow
{
    public abstract string Label { get; }

    public sealed override string ToString() => Label;

    /// <summary>False for section headers and "No results": they can't be chosen.</summary>
    public virtual bool Selectable => true;

    /// <summary>Opens what the row stands for.</summary>
    public virtual void Open(Navigator navigator) { }

    /// <summary>What to keep in the recent searches once this row is opened; null for rows that can't be opened.</summary>
    public virtual RecentSearch? ToRecent() => null;

    public static List<SearchRow> From(IReadOnlyList<SearchGroup> groups)
    {
        if (groups.Count == 0) return new List<SearchRow> { new SearchEmptyRow() };
        var rows = new List<SearchRow>();
        foreach (var group in groups)
        {
            rows.Add(new SearchHeaderRow(group.Title));
            foreach (var item in group.Items)
                rows.Add(item switch
                {
                    TeamResult t => new SearchTeamRow(t),
                    GameResult g => new SearchGameRow(g),
                    DayResult d => new SearchDayRow(d),
                    PlayerResult p => new SearchPlayerRow(p.Player),
                    _ => throw new InvalidOperationException("Unknown search result."),
                });
        }
        return rows;
    }
}

public sealed record SearchHeaderRow(string Title) : SearchRow
{
    public override string Label => Title;
    public override bool Selectable => false;
}

public sealed record SearchEmptyRow : SearchRow
{
    public string Text => "No results";
    public override string Label => Text;
    public override bool Selectable => false;
}

public sealed record SearchTeamRow(TeamResult Team) : SearchRow
{
    public int TeamId => Team.TeamId;
    public string Season => Team.Season;
    public string Abbreviation => Team.Abbreviation;
    public string Text => Team.Name;
    public string Detail => Team.Abbreviation;
    public override string Label => $"{Team.Name}, team";
    public override void Open(Navigator navigator) => navigator.Go("Team", new TeamRef(Team.TeamId, Team.Season));

    public override RecentSearch ToRecent() =>
        new(RecentKind.Team, Team.TeamId.ToString(CultureInfo.InvariantCulture), Team.Season, Text, Detail);
}

public sealed record SearchGameRow(GameResult Game) : SearchRow
{
    public int AwayTeamId => Game.AwayTeamId;
    public int HomeTeamId => Game.HomeTeamId;
    public string Season => Game.Season;
    public string AwayAbbr => Game.AwayAbbr;
    public string HomeAbbr => Game.HomeAbbr;

    public string Text => $"{Game.AwayAbbr} {Game.AwayPts?.ToString(CultureInfo.CurrentCulture)} at {Game.HomeAbbr} {Game.HomePts?.ToString(CultureInfo.CurrentCulture)}"
        .Replace("  ", " ").Trim();

    public string Detail => $"{Game.Date.ToString("MMM d, yyyy", CultureInfo.CurrentCulture)} · {Game.Status}";
    public override string Label => $"{Text}, {Detail}, game";
    public override void Open(Navigator navigator) => navigator.Go("Game", Game.GameId);

    public override RecentSearch ToRecent() => new(RecentKind.Game, Game.GameId, "", Text, Detail);
}

public sealed record SearchDayRow(DayResult Day) : SearchRow
{
    public string Text => Day.Date.ToString("dddd, MMM d, yyyy", CultureInfo.CurrentCulture);
    public string Detail => Day.GameCount == 1 ? "1 game" : $"{Day.GameCount} games";
    public override string Label => $"{Text}, {Detail}, day";
    public override void Open(Navigator navigator) => navigator.Go("Games", Day.Date);

    public override RecentSearch ToRecent() =>
        new(RecentKind.Day, Day.Date.ToString(RecentDayFormat, CultureInfo.InvariantCulture), "", Text, Detail);

    /// <summary>How a day is written as a recent search's Id.</summary>
    public const string RecentDayFormat = "yyyy-MM-dd";
}

public sealed record SearchPlayerRow(Player Player) : SearchRow
{
    public int PlayerId => Player.PlayerId;
    public string Text => Player.Name;
    public string Detail => Seasons.Career(Player.FromYear, Player.ToYear, DateOnly.FromDateTime(DateTime.Now));
    public override string Label => $"{Player.Name}, player";
    public override void Open(Navigator navigator) => navigator.Go("Player", Player.PlayerId);

    public override RecentSearch ToRecent() =>
        new(RecentKind.Player, Player.PlayerId.ToString(CultureInfo.InvariantCulture), "", Text, $"{Player.FromYear}–{Player.ToYear + 1}"); // the years: "present" would grow old
}

/// <summary>
/// A result chosen before, shown while the box is empty. It opens by its saved id, so an item that no longer exists
/// (a database reset, say) lands on that page's own "not found" state. An id that doesn't parse opens nothing.
/// </summary>
public sealed record SearchRecentRow(RecentSearch Recent) : SearchRow
{
    public string Text => Recent.Text ?? "";
    public string Detail => Recent is { Kind: RecentKind.Player, Detail: { } years } && years.Split('–') is [var first, var last]
        && int.TryParse(first, out var from) && int.TryParse(last, out var to) ? Seasons.Career(from, to - 1, DateOnly.FromDateTime(DateTime.Now)) : Recent.Detail ?? "";
    public override string Label => Detail.Length == 0 ? $"{Text}, recent" : $"{Text}, {Detail}, recent";

    public override RecentSearch ToRecent() => Recent; // opening it again moves it to the front

    public override void Open(Navigator navigator)
    {
        var id = Recent.Id ?? "";
        switch (Recent.Kind)
        {
            case RecentKind.Team when int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var teamId):
                navigator.Go("Team", new TeamRef(teamId, Recent.Season ?? ""));
                break;
            case RecentKind.Game when id.Length > 0:
                navigator.Go("Game", id);
                break;
            case RecentKind.Day when DateOnly.TryParseExact(id, SearchDayRow.RecentDayFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day):
                navigator.Go("Games", day);
                break;
            case RecentKind.Player when int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var playerId):
                navigator.Go("Player", playerId);
                break;
        }
    }
}

/// <summary>An example question for the advanced search.</summary>
/// <param name="Records">Opens the records and milestones instead of asking.</param>
public sealed record SearchExampleRow(string Text, bool Records = false) : SearchRow
{
    public string Glyph => Records ? "\uE734" : "\uE721";
    public override string Label => Records ? Text : $"{Text}, example question";
}

/// <summary>Picks a row's template by its type.</summary>
public sealed class SearchRowTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Header { get; set; }
    public DataTemplate? Empty { get; set; }
    public DataTemplate? Team { get; set; }
    public DataTemplate? Game { get; set; }
    public DataTemplate? Day { get; set; }
    public DataTemplate? Player { get; set; }
    public DataTemplate? Recent { get; set; }
    public DataTemplate? Example { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        SearchHeaderRow => Header,
        SearchEmptyRow => Empty,
        SearchTeamRow => Team,
        SearchGameRow => Game,
        SearchDayRow => Day,
        SearchPlayerRow => Player,
        SearchRecentRow => Recent,
        SearchExampleRow => Example,
        _ => null,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
