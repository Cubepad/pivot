using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media.Imaging;
using Pivot.App.Views;
using Pivot.Core.Shots;
using Pivot.Core.Stats;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>Whom a picture is about: a player, or a team when <see cref="PlayerId"/> is 0.</summary>
/// <param name="Season">Whose colours and logo the team has.</param>
public sealed record ShareSubject(int PlayerId, string Name, int TeamId, string Season, string TeamAbbr = "");

/// <summary>
/// The pictures <see cref="ShareDialog"/> copies and saves: who and what it is, the chart or numbers, and where they are from. They are laid
/// out for themselves rather than cut from a page, so there are no buttons in them and they look the same from any window.
/// </summary>
internal static class SharePicture
{
    private const string Primary = "TextFillColorPrimaryBrush", Secondary = "TextFillColorSecondaryBrush";

    /// <summary>A shot chart: hot spots, or every shot.</summary>
    public static FrameworkElement Shots(ShareSubject who, string about, ShotChart chart, bool every)
    {
        var court = new CourtChart { IsPicture = true };
        court.Show(chart, every, who.Name);
        return Frame(680, Heading(who, about, 72), court);
    }

    /// <summary>A player's line in one game.</summary>
    public static FrameworkElement StatLine(SavedPerformance p)
    {
        var numbers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 28 };
        if (p.Score is { } score) numbers.Children.Add(new ScoreBadge { IsStill = true, Score = score, Size = 26 });
        foreach (var (value, label) in new[] { (p.Pts.ToString(CultureInfo.CurrentCulture), "PTS"), (StatFormat.Count(p.Reb), "REB"), (StatFormat.Count(p.Ast), "AST") })
        {
            var name = Text(label, 14, Secondary);
            (name.VerticalAlignment, name.Margin) = (VerticalAlignment.Bottom, new Thickness(0, 0, 0, 8));
            numbers.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Text(value, 40, Primary, bold: true), name } });
        }
        var body = new StackPanel { Spacing = 8, Children = { numbers, Text(p.ShootingText, 16, Primary) } };
        if (p.OtherText.Length > 0) body.Children.Add(Text(p.OtherText, 16, Secondary));
        return Frame(560, Heading(new ShareSubject(p.PlayerId, p.Name, p.TeamId, p.Season), $"{p.TeamAbbr} {p.GameText} \u00b7 {p.DateText}", 88), body);
    }

    /// <summary>Two to four players side by side, the best number of each row marked in its player's colour.</summary>
    /// <param name="players">Each with what stands under the name: a season, or years.</param>
    public static FrameworkElement Comparison(IReadOnlyList<(ShareSubject Who, string About)> players, string title, IReadOnlyList<RowSection> sections)
    {
        var table = new Grid { ColumnSpacing = 12 };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        foreach (var _ in players) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Put(FrameworkElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            table.Children.Add(element);
        }

        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < players.Count; i++)
        {
            var (who, about) = players[i];
            var (name, note) = (Text(who.Name, 16, Primary, bold: true), Text(about, 13, Secondary));
            foreach (var t in new[] { name, note }) (t.TextAlignment, t.TextWrapping) = (TextAlignment.Center, TextWrapping.Wrap);
            var picture = Picture(who, 88);
            picture.HorizontalAlignment = HorizontalAlignment.Center;
            Put(new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 12), Children = { picture, name, note } }, 0, i + 1);
        }
        var at = 1;
        foreach (var section in sections)
        {
            foreach (var row in section.Rows)
            {
                table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
                var label = Text(row.Label, 14, Secondary);
                label.VerticalAlignment = VerticalAlignment.Center;
                Put(label, at, 0);
                for (var i = 0; i < row.Sides.Count; i++)
                {
                    var side = row.Sides[i];
                    var value = Text(side.Text, 15, Primary, side.Leads);
                    (value.HorizontalAlignment, value.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
                    var cell = new Grid { Width = 76, Height = 26, HorizontalAlignment = HorizontalAlignment.Center };
                    if (side.Leads) cell.Children.Add(new Border { Background = side.Brush, Opacity = 0.3, CornerRadius = new CornerRadius(6) });
                    cell.Children.Add(value);
                    Put(cell, at, i + 1);
                }
                at++;
            }
            if (ReferenceEquals(section, sections[^1])) continue;
            table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(17) });
            var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center, Style = CourtChart.Themed("Border", "Background", "DividerStrokeColorDefaultBrush") };
            Grid.SetColumnSpan(line, players.Count + 1);
            Put(line, at++, 0);
        }
        return Frame(160 + 170 * players.Count, Text(title, 20, Primary, bold: true), table);
    }

    // ---- Parts ----

    private static Grid Heading(ShareSubject who, string about, double size)
    {
        var name = Text(who.Name, 24, Primary, bold: true);
        name.TextWrapping = TextWrapping.Wrap;
        var note = Text(about, 15, Secondary);
        note.TextWrapping = TextWrapping.Wrap;
        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { name, note } };
        Grid.SetColumn(words, 1);
        return new Grid
        {
            ColumnSpacing = 16,
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } },
            Children = { Picture(who, size), words },
        };
    }

    /// <summary>The player's photo or the team's logo, on the team's colour.</summary>
    private static Grid Picture(ShareSubject who, double size)
    {
        var tile = new TeamTile();
        if (who.PlayerId == 0) tile.Children.Add(new TeamLogo { Size = size * 0.7, Abbreviation = who.TeamAbbr, Season = who.Season, TeamId = who.TeamId, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        tile.SetTeam(who.TeamId, who.Season);
        var picture = new Grid { Width = size, Height = size, Children = { tile } };
        if (who.PlayerId != 0) picture.Children.Add(new Headshot { Size = size, IsCutout = true, DisplayName = who.Name, PlayerId = who.PlayerId });
        return picture;
    }

    private static Border Frame(double width, FrameworkElement heading, FrameworkElement body)
    {
        var from = Text("Stats from NBA.com", 12, Secondary);
        (from.HorizontalAlignment, from.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Center);
        var name = Text("Pivot", 14, Primary, bold: true);
        name.VerticalAlignment = VerticalAlignment.Center;
        var mark = new Image { Width = 20, Height = 20, Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "TitleBarIcon.png"))) };
        var foot = new Grid { Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { mark, name } }, from } };
        return new Border
        {
            Width = width, Padding = new Thickness(28), Style = CourtChart.Themed("Border", "Background", "SolidBackgroundFillColorBaseBrush"),
            Child = new StackPanel { Spacing = 20, Children = { heading, body, foot } },
        };
    }

    private static TextBlock Text(string text, double size, string brush, bool bold = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, Style = CourtChart.Themed("TextBlock", "Foreground", brush), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return block;
    }
}
