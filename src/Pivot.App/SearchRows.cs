using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
}

public sealed record SearchDayRow(DayResult Day) : SearchRow
{
    public string Text => Day.Date.ToString("dddd, MMM d, yyyy", CultureInfo.CurrentCulture);
    public string Detail => Day.GameCount == 1 ? "1 game" : $"{Day.GameCount} games";
    public override string Label => $"{Text}, {Detail}, day";
    public override void Open(Navigator navigator) => navigator.Go("Games", Day.Date);
}

public sealed record SearchPlayerRow(Player Player) : SearchRow
{
    public int PlayerId => Player.PlayerId;
    public string Text => Player.Name;
    public string Detail => $"{Player.FromYear}–{Player.ToYear + 1}";
    public override string Label => $"{Player.Name}, player";
    public override void Open(Navigator navigator) => navigator.Go("Player", Player.PlayerId);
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

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        SearchHeaderRow => Header,
        SearchEmptyRow => Empty,
        SearchTeamRow => Team,
        SearchGameRow => Game,
        SearchDayRow => Day,
        SearchPlayerRow => Player,
        _ => null,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
