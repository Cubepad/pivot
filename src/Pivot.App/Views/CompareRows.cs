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

/// <summary>One player's bar in a stat row. Exactly one of the two value texts is visible.</summary>
public sealed record BarItem(string ValueText, string AutomationName, GridLength Fill, GridLength Rest, Brush Brush, Visibility NormalVisibility, Visibility LeaderVisibility);

public sealed record StatRowItem(string Label, IReadOnlyList<BarItem> Bars);

public sealed record RowSection(string Title, IReadOnlyList<StatRowItem> Rows);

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
        ("Box score", ["GP", "PTS", "REB", "OREB", "DREB", "AST", "STL", "BLK", "TOV", "PF", "MIN", "PLUS_MINUS"]),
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
            if (items.Count > 0) result.Add(new RowSection(title, items));
        }
        return result;
    }

    private static StatRowItem Row(StatRow row, StatView view, IReadOnlyList<string> names, IReadOnlyList<Brush> brushes)
    {
        var label = row.Key == "GP" ? "Games" : StatFormat.Label(row.Key);
        var fractions = StatFormat.BarFractions(row.Values);
        var bars = row.Values.Select((v, i) =>
        {
            var leader = row.LeaderIndexes.Contains(i);
            var text = row.Key == "GP" ? StatFormat.Format(row.Key, v, StatView.Totals) : StatFormat.Format(row.Key, v, view);
            var who = i < names.Count ? names[i] : $"Player {i + 1}";
            return new BarItem(text, $"{who}: {text}",
                new GridLength(fractions[i], GridUnitType.Star),
                new GridLength(1 - fractions[i], GridUnitType.Star),
                brushes[i],
                leader ? Visibility.Collapsed : Visibility.Visible,
                leader ? Visibility.Visible : Visibility.Collapsed);
        }).ToList();
        return new StatRowItem(label, bars);
    }
}
