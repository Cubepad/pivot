using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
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

/// <summary>
/// One player's bar in a stat row: bold and in full colour for the leader, dimmed for the others. The track has four columns:
/// <see cref="LeftRest"/>, <see cref="LeftFill"/>, <see cref="RightFill"/> and <see cref="RightRest"/>, and the bar sits in
/// <see cref="FillColumn"/> (1 or 2). An ordinary bar fills from the left edge, using only the right two columns. A signed bar
/// (rTS%, plus-minus) grows from a zero line at the centre, left when negative and right when positive, with the line shown. Side by side (two players) a bar is <see cref="Length"/> long out of that and <see cref="Rest"/>.
/// </summary>
public sealed record BarItem(string ValueText, string AutomationName, GridLength LeftRest, GridLength LeftFill, GridLength RightFill,
    GridLength RightRest, int FillColumn, Visibility ZeroLineVisibility, Brush Brush, Windows.UI.Text.FontWeight Weight, double Opacity,
    GridLength Length, GridLength Rest);

public sealed record StatRowItem(string Label, IReadOnlyList<BarItem> Bars)
{
    public BarItem Left => Bars[0];
    public BarItem Right => Bars[^1];
}

/// <summary>A column heading: a player over their colour.</summary>
public sealed record ColumnHeading(string Name, Brush Brush);

public sealed record RowSection(string Title, IReadOnlyList<ColumnHeading> Players, IReadOnlyList<StatRowItem> Rows)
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

/// <summary>Projects Core's stat rows into the bar rows the Compare page draws.</summary>
public static class CompareRows
{
    private static readonly (string Title, string[] Keys)[] Sections =
    {
        ("Box score", ["GP", "SCORE", "PTS", "REB", "OREB", "DREB", "AST", "STL", "BLK", "TOV", "PF", "MIN", "PLUS_MINUS"]),
        ("Shooting", ["FG%", "FGM", "FGA", "3P%", "FG3M", "FG3A", "FT%", "FTM", "FTA"]),
        ("Advanced", ["TS%", "rTS%", "EFG%", "USG%", "AST/TO"]),
    };

    /// <summary>
    /// Groups rows into sections. <paramref name="names"/> and <paramref name="brushes"/> are the players' in slot order;
    /// <paramref name="gamesPlayed"/>, when given, becomes a "Games" row (no leader).
    /// </summary>
    public static IReadOnlyList<RowSection> Build(IReadOnlyList<StatRow> rows, StatView view, IReadOnlyList<string> names,
        IReadOnlyList<Brush> brushes, IReadOnlyList<int>? gamesPlayed = null)
    {
        var headings = names.Select((n, i) => new ColumnHeading(n, brushes[i])).ToList();
        StatRowItem MakeRow(StatRow row) => Row(row, view, names, brushes);

        var byKey = rows.ToDictionary(r => r.Key);
        if (gamesPlayed != null)
            byKey["GP"] = new StatRow("GP", gamesPlayed.Select(g => (double?)g).ToList(), []);

        var unplaced = rows.Where(r => !Sections.Any(s => s.Keys.Contains(r.Key))).Select(MakeRow).ToList();
        var result = new List<RowSection>();
        foreach (var (title, keys) in Sections)
        {
            var items = new List<StatRowItem>();
            foreach (var key in keys)
            {
                if (!byKey.TryGetValue(key, out var row)) continue;
                items.Add(MakeRow(row));
            }
            // Keys Core adds later still show up, at the end of the first section.
            if (result.Count == 0) items.AddRange(unplaced);
            if (items.Count > 0) result.Add(new RowSection(title, headings, items));
        }
        return result;
    }

    private static StatRowItem Row(StatRow row, StatView view, IReadOnlyList<string> names, IReadOnlyList<Brush> brushes)
    {
        var label = row.Key == "GP" ? "Games" : StatFormat.Label(row.Key);
        var fractions = StatFormat.BarFractions(row.Key, row.Values);
        var signed = StatFormat.IsSigned(row.Key);
        var bars = row.Values.Select((v, i) =>
        {
            var leader = row.LeaderIndexes.Contains(i);
            var text = row.Key == "GP" ? StatFormat.Format(row.Key, v, StatView.Totals) : StatFormat.Format(row.Key, v, view);
            var who = i < names.Count ? names[i] : $"Player {i + 1}";
            var f = fractions[i];
            static GridLength Star(double v) => new(Math.Max(0, v), GridUnitType.Star);
            // Signed: each half of the track is one unit wide. Otherwise the bar uses the right two columns only.
            var (leftRest, leftFill, rightFill, rightRest) = !signed ? (0.0, 0.0, f, 1 - f)
                : f < 0 ? (1 + f, -f, 0.0, 1.0)
                : (1.0, 0.0, f, 1 - f);
            return new BarItem(text, $"{who}: {text}",
                Star(leftRest), Star(leftFill), Star(rightFill), Star(rightRest),
                signed && f < 0 ? 1 : 2,
                signed ? Visibility.Visible : Visibility.Collapsed,
                brushes[i],
                leader ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
                leader || row.LeaderIndexes.Count == 0 ? 1 : 0.4,
                Star(f), Star(1 - Math.Max(0, f)));
        }).ToList();
        return new StatRowItem(label, bars);
    }
}
