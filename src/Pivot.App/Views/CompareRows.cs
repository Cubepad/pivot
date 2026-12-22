using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Pivot.App.Controls;
using Pivot.Core.Compare;
using Pivot.Core.Stats;

namespace Pivot.App.Views;

/// <summary>
/// A player chip in the Compare header; <see cref="Brush"/> is the player's slot colour. <see cref="Season"/> and
/// <see cref="Seasons"/> fill the chip's season picker, shown as <see cref="SeasonVisibility"/> ("This season" mode only).
/// </summary>
public sealed record ChipItem(int PlayerId, string Name, string Years, Brush Brush, string Season, IReadOnlyList<string> Seasons,
    Visibility SeasonVisibility);

/// <summary>
/// One player's bar in a stat row. Exactly one of the two value texts is visible. The track has four columns:
/// <see cref="LeftRest"/>, <see cref="LeftFill"/>, <see cref="RightFill"/> and <see cref="RightRest"/>, and the bar sits in
/// <see cref="FillColumn"/> (1 or 2). An ordinary bar fills from the left edge, using only the right two columns. A signed bar
/// (rTS%, plus-minus) grows from a zero line at the centre, left when negative and right when positive, with the line shown.
/// </summary>
public sealed record BarItem(string ValueText, string AutomationName, GridLength LeftRest, GridLength LeftFill, GridLength RightFill,
    GridLength RightRest, int FillColumn, Visibility ZeroLineVisibility, Brush Brush, Visibility NormalVisibility, Visibility LeaderVisibility);

public sealed record StatRowItem(string Label, IReadOnlyList<BarItem> Bars);

/// <summary>A column heading: a player over their colour.</summary>
public sealed record ColumnHeading(string Name, Brush Brush);

public sealed record RowSection(string Title, IReadOnlyList<ColumnHeading> Players, IReadOnlyList<StatRowItem> Rows);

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
    /// Groups rows into sections. <paramref name="names"/> are the players in slot order (for screen readers);
    /// <paramref name="gamesPlayed"/>, when given, becomes a "Games" row (no leader).
    /// </summary>
    public static IReadOnlyList<RowSection> Build(IReadOnlyList<StatRow> rows, StatView view, IReadOnlyList<string> names,
        ElementTheme theme, IReadOnlyList<int>? gamesPlayed = null)
    {
        var brushes = Enumerable.Range(0, Math.Max(names.Count, rows.FirstOrDefault()?.Values.Count ?? 0))
            .Select(i => (Brush)PlayerColors.BrushFor(i, theme)).ToList();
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
                leader ? Visibility.Collapsed : Visibility.Visible,
                leader ? Visibility.Visible : Visibility.Collapsed);
        }).ToList();
        return new StatRowItem(label, bars);
    }
}
