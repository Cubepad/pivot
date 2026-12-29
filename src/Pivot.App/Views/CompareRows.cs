using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Pivot.App.Controls;
using Pivot.Core.Compare;
using Pivot.Core.Stats;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>
/// A player's card at the top of Compare; <see cref="Brush"/> is their colour in the comparison. <see cref="Season"/> and
/// <see cref="Seasons"/> fill the season picker, shown when <see cref="PickSeason"/> ("By season" mode only).
/// <see cref="LeadsText"/> says how many of the stats below they lead.
/// </summary>
public sealed record ChipItem(int PlayerId, string Name, string Years, Brush Brush, string Season, IReadOnlyList<string> Seasons,
    bool PickSeason, PlayerTeam Team, double Score, string LeadsText);

/// <summary>A column or side of a comparison: a player or team, and their colour.</summary>
public sealed record ColumnHeading(string Name, Brush Brush);

public sealed record RowSection(string Title, IReadOnlyList<ColumnHeading> Players, IReadOnlyList<CompareRowItem> Rows)
{
    public ColumnHeading Left => Players[0];
    public ColumnHeading Right => Players[^1];
}

public sealed record PointsItem(string Text, Brush Brush);

/// <summary>A shared game in the head-to-head list; clicking it opens <see cref="GameId"/>.</summary>
public sealed record H2HGameItem(string Date, string SeasonType, string Teams, IReadOnlyList<PointsItem> Points, string GameId,
    string AutomationName)
{
    /// <summary>ListViewItem's accessible name comes from the item's ToString().</summary>
    public override string ToString() => AutomationName;
}

/// <summary>Projects Core's stat rows into the sections the Compare page draws.</summary>
public static class CompareRows
{
    private const string Main = "Main numbers", Rest = "Everything else";

    private static readonly (string Title, string[] Keys)[] Sections =
    {
        (Main, ["SCORE", "PTS", "REB", "AST", "STL", "BLK"]),
        ("Shooting", ["TS%", "rTS%", "EFG%", "FG%", "3P%", "FT%"]),
        (Rest, ["GP", "MIN", "PLUS_MINUS", "USG%", "OFF_RTG", "DEF_RTG", "NET_RTG", "TOV", "AST/TO", "OREB", "DREB", "PF"]),
    };

    /// <summary>Makes and tries have no rows of their own: they stand beside the percentage they make up.</summary>
    private static readonly Dictionary<string, (string Made, string Tried)> Shots = new()
    {
        ["FG%"] = ("FGM", "FGA"), ["3P%"] = ("FG3M", "FG3A"), ["FT%"] = ("FTM", "FTA"),
    };

    /// <summary>Whether a stat has a row of its own, and so counts in "leads 5 of 20 stats".</summary>
    public static bool HasRow(string key) => !Shots.Values.Any(s => s.Made == key || s.Tried == key);

    /// <summary>
    /// Groups rows into sections. <paramref name="names"/> and <paramref name="brushes"/> are the players' in slot order;
    /// <paramref name="gamesPlayed"/>, when given, becomes a "Games" row (no leader).
    /// </summary>
    public static IReadOnlyList<RowSection> Build(IReadOnlyList<StatRow> rows, StatView view, IReadOnlyList<string> names,
        IReadOnlyList<Brush> brushes, IReadOnlyList<int>? gamesPlayed = null)
    {
        var headings = names.Select((n, i) => new ColumnHeading(n, brushes[i])).ToList();
        var byKey = rows.ToDictionary(r => r.Key);
        if (gamesPlayed != null)
            byKey["GP"] = new StatRow("GP", gamesPlayed.Select(g => (double?)g).ToList(), []);

        // Keys Core adds later still show up, at the end of the last section.
        var unplaced = rows.Select(r => r.Key).Where(k => HasRow(k) && !Sections.Any(s => s.Keys.Contains(k)));
        return Sections.Select(s => new RowSection(s.Title, headings, (s.Title == Rest ? s.Keys.Concat(unplaced) : s.Keys)
                .Where(byKey.ContainsKey).Select(k => Row(byKey[k], byKey, view, names, brushes, bars: s.Title == Main)).ToList()))
            .Where(s => s.Rows.Count > 0).ToList();
    }

    private static CompareRowItem Row(StatRow row, Dictionary<string, StatRow> byKey, StatView view, IReadOnlyList<string> names,
        IReadOnlyList<Brush> brushes, bool bars)
    {
        var label = row.Key == "GP" ? "Games" : StatFormat.Label(row.Key);
        var fractions = bars ? StatFormat.BarFractions(row.Key, row.Values) : [];
        return new CompareRowItem(label, row.Values.Select((v, i) =>
        {
            var text = StatFormat.Format(row.Key, v, row.Key == "GP" ? StatView.Totals : view);
            var note = "";
            if (Shots.TryGetValue(row.Key, out var shots) && byKey.TryGetValue(shots.Made, out var made) && byKey.TryGetValue(shots.Tried, out var tried)
                && made.Values[i] is { } m && tried.Values[i] is { } t)
                note = $"{StatFormat.Format(shots.Made, m, view)} of {StatFormat.Format(shots.Tried, t, view)}";
            var leads = row.LeaderIndexes.Contains(i);
            var spoken = $"{(i < names.Count ? names[i] : $"Player {i + 1}")} {label}: {text}{(note.Length > 0 ? $", {note}" : "")}{(leads ? ", best" : "")}";
            return new CompareSide(text, spoken, brushes[i], leads, row.LeaderIndexes.Count == 0, note, bars ? fractions[i] : null);
        }).ToList());
    }
}
