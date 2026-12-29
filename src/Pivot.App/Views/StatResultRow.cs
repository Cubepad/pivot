using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.App.Controls;
using Pivot.Core.Layout;
using Pivot.Core.StatSearch;

namespace Pivot.App.Views;

/// <summary>One result with the columns to show. <see cref="Asked"/> holds the stats the question named, which stand out.</summary>
/// <param name="Marked">The row someone came for: it has a mark in front.</param>
public sealed record StatResultItem(StatRow Row, StatQuery Query, IReadOnlyList<string> Columns, IReadOnlySet<string> Asked, bool Marked = false, double NameWidth = StatResultRow.NameWidth)
{
    /// <summary>"at UTA · W 119–115 · 14 Dec 2026", or "LAL · 23 games".</summary>
    public string Context
    {
        get
        {
            var r = Row;
            if (r.Date is { } date)
                return $"{(Query.Teams ? "" : r.TeamAbbr + " ")}{(r.Home ? "vs" : "at")} {r.OpponentAbbr} · {(r.Won ? "W" : "L")} {r.TeamPts}–{r.OpponentPts} · {date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}";
            if (r is { From: { } from, To: { } to })
                return $"{(Query.Teams || r.TeamAbbr.Length == 0 ? "" : r.TeamAbbr + " \u00b7 ")}{from.ToString("d MMM yyyy", CultureInfo.CurrentCulture)} \u2013 {to.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}{(r.Active ? " \u00b7 still going" : "")}";
            var games = Query.Units(r.Games);
            if (Query.BySeries) // "DEN vs LAL · 2022-23 · 4 games"
                return string.Join(" · ", new[] { $"{(Query.Teams ? "" : r.TeamAbbr + " ")}vs {r.OpponentAbbr}", r.Season, games }.Where(s => s.Length > 0));
            var career = !Query.BySeason && Query.Period == StatPeriod.AllTime; // the latest team wouldn't stand for all of it
            return string.Join(" · ", new[] { Query.Teams || career ? "" : r.TeamAbbr, Query.BySeason ? r.Season : "", Query.Show == StatShow.Counts ? "" : games }.Where(s => s.Length > 0));
        }
    }

    /// <summary>"East Finals, Game 6 · 4th quarter", or as much of it as there is to say.</summary>
    public string Place => string.Join(" \u00b7 ", new[] { Row.Stage, Row.Part }.Where(s => s.Length > 0));

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => $"{Row.Rank}. {Row.Name}, {(Place.Length > 0 ? Place + ", " : "")}{Context}, " +
        string.Join(", ", Columns.Select(c => $"{StatNames.Cell(c, Row.Values.GetValueOrDefault(c), Query.Show)} {StatNames.Plural(c)}"));
}

/// <summary>A result row: rank, picture, name with its context, a bookmark for one player's game, and the stat cells.</summary>
public sealed partial class StatResultRow : UserControl
{
    /// <summary>The name column's least width, shared with the header.</summary>
    public const double NameWidth = 380;

    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(StatResultItem), typeof(StatResultRow), new PropertyMetadata(null, (d, _) => ((StatResultRow)d).Render()));

    private readonly StatRowPanel _panel = new() { MinName = NameWidth, MinHeight = 56 };
    private readonly TextBlock _rank = new() { Width = 32, VerticalAlignment = VerticalAlignment.Center };
    private readonly Headshot _headshot = new() { Size = 40, VerticalAlignment = VerticalAlignment.Center };
    private readonly TeamLogo _logo = new() { Size = 36, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _name = new() { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _context = new() { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
    // "East Finals, Game 6", for a playoff game or series.
    private readonly TextBlock _stage = new() { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
    private readonly SaveToggle _save = new() { VerticalAlignment = VerticalAlignment.Center };
    // In front of the row and behind it, out to the list item's own edges.
    private readonly Border _mark = new() { Style = (Style)Application.Current.Resources["MarkedRowStyle"], Visibility = Visibility.Collapsed };
    // Each cell holds the text of a stat or, in the score's column, a badge.
    private readonly List<(Grid Cell, TextBlock Text, ScoreBadge Badge)> _cells = new();

    public StatResultRow()
    {
        var resources = Application.Current.Resources;
        _rank.Style = (Style)resources["StatHeaderTextStyle"]; // secondary text that follows the theme
        _rank.HorizontalAlignment = HorizontalAlignment.Left;
        _context.Style = (Style)resources["StatHeaderTextStyle"];
        _context.HorizontalAlignment = HorizontalAlignment.Left;
        _stage.Style = (Style)resources["StatHeaderTextStyle"];
        _stage.HorizontalAlignment = HorizontalAlignment.Left;

        var name = new Grid { ColumnSpacing = 12 };
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            name.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var picture = new Grid { Width = 40, Children = { _headshot, _logo } };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { _name, _stage, _context }, Margin = new Thickness(0, 6, 0, 6) };
        Grid.SetColumn(picture, 1);
        Grid.SetColumn(text, 2);
        Grid.SetColumn(_save, 3);
        foreach (var child in new UIElement[] { _rank, picture, text, _save }) name.Children.Add(child);
        _panel.Children.Add(name);
        Content = new Grid { Children = { _mark, _panel } };
    }

    public StatResultItem? Item { get => (StatResultItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    private void Render()
    {
        if (Item is not { } item) return;
        var row = item.Row;
        _mark.Visibility = item.Marked ? Visibility.Visible : Visibility.Collapsed;
        _panel.MinName = item.NameWidth;
        _rank.Text = row.Rank > 0 ? row.Rank.ToString(CultureInfo.CurrentCulture) : "";
        _name.Text = row.Name;
        _context.Text = item.Context;
        _stage.Text = item.Place;
        _stage.Visibility = item.Place.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var player = row.PlayerId != 0;
        _headshot.Visibility = player ? Visibility.Visible : Visibility.Collapsed;
        _logo.Visibility = player ? Visibility.Collapsed : Visibility.Visible;
        if (player)
        {
            _headshot.DisplayName = row.Name;
            _headshot.PlayerId = row.PlayerId;
        }
        else
        {
            _logo.Abbreviation = row.TeamAbbr;
            _logo.Season = row.Season;
            _logo.TeamId = row.TeamId;
        }
        // A game can be kept: the player's performance in it, or for a team the game itself.
        _save.Visibility = row.GameId.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _save.PlayerId = row.PlayerId;
        _save.Subject = player ? $"{row.Name}'s performance" : "game";
        _save.GameId = row.GameId;

        while (_cells.Count < item.Columns.Count)
        {
            var text = new TextBlock { Style = (Style)Application.Current.Resources["StatNumberTextStyle"] };
            var badge = new ScoreBadge { HorizontalAlignment = HorizontalAlignment.Right };
            var cell = new Grid { Children = { text, badge } };
            _cells.Add((cell, text, badge));
            _panel.Children.Add(cell);
        }
        for (var i = 0; i < _cells.Count; i++)
        {
            var used = i < item.Columns.Count;
            var (cell, text, badge) = _cells[i];
            cell.Visibility = used ? Visibility.Visible : Visibility.Collapsed;
            if (!used) continue;
            var stat = item.Columns[i];
            var score = stat == StatNames.Score;
            badge.Visibility = score ? Visibility.Visible : Visibility.Collapsed;
            text.Visibility = score ? Visibility.Collapsed : Visibility.Visible;
            badge.IsAverage = item.Query.Show != StatShow.Games;
            if (score) badge.Score = row.Values.GetValueOrDefault(stat) ?? double.NaN;
            text.Text = StatNames.Cell(stat, row.Values.GetValueOrDefault(stat), item.Query.Show);
            text.FontWeight = item.Asked.Contains(stat) ? FontWeights.Bold : FontWeights.Normal;
            text.Opacity = item.Asked.Count == 0 || item.Asked.Contains(stat) ? 1 : 0.72;
        }
    }

    /// <summary>The headings above the rows: each sorts by its column, and the sorted one stands out with an arrow.</summary>
    public static void FillHeader(StatRowPanel header, StatQuery query, IReadOnlyList<string> columns, Action<string> sort)
    {
        var resources = Application.Current.Resources;
        header.Children.Clear();
        header.Children.Add(new TextBlock
        {
            Text = query.Teams ? "Team" : "Player", Margin = new Thickness(96, 0, 0, 0),
            Style = (Style)resources["StatHeaderTextStyle"], HorizontalAlignment = HorizontalAlignment.Left,
        });
        foreach (var stat in columns)
        {
            var sorted = query.Sort == stat;
            var button = new Button
            {
                Style = (Style)resources["StatSortHeaderStyle"],
                Content = new TextBlock
                {
                    Text = (stat == StatNames.Games ? query.Units(2)[2..].ToUpperInvariant() : StatNames.Short(stat)) + (sorted ? query.Descending ? " ↓" : " ↑" : ""), FontSize = 12, TextWrapping = TextWrapping.NoWrap,
                    FontWeight = sorted ? FontWeights.SemiBold : FontWeights.Normal,
                },
            };
            AutomationProperties.SetName(button, $"Sort by {StatNames.Plural(stat)}" + (sorted ? query.Descending ? ", sorted highest first" : ", sorted lowest first" : ""));
            ToolTipService.SetToolTip(button, $"Sort by {StatNames.Plural(stat)}");
            button.Click += (_, _) => sort(stat);
            header.Children.Add(button);
        }
    }

    /// <summary>A header that only names the columns, for a list with an order of its own.</summary>
    public static void FillNames(StatRowPanel header, IReadOnlyList<string> columns, double name)
    {
        header.MinName = name;
        header.Children.Clear();
        header.Children.Add(new TextBlock());
        foreach (var stat in columns)
        {
            var text = new TextBlock { Text = StatNames.Short(stat), Style = (Style)Application.Current.Resources["StatHeaderTextStyle"], HorizontalAlignment = HorizontalAlignment.Right };
            ToolTipService.SetToolTip(text, StatNames.Plural(stat));
            header.Children.Add(text);
        }
    }

    /// <summary>
    /// The columns that fit: every stat the question named, then the usual ones in order while there is room.
    /// </summary>
    public static IReadOnlyList<string> Fit(IReadOnlyList<string> columns, IReadOnlySet<string> asked, double width, double name = NameWidth)
    {
        const double cell = 62;
        var room = Math.Max(1, (int)((width - name) / cell));
        var spare = Math.Max(0, room - columns.Count(asked.Contains));
        return columns.Where(c => asked.Contains(c) || spare-- > 0).ToList();
    }
}
