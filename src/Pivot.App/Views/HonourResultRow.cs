using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Pivot.App.Controls;
using Pivot.Core.StatSearch;
using Pivot.Core.Stats;

namespace Pivot.App.Views;

/// <summary>A row of the answer to a question about awards or the draft.</summary>
public sealed record HonourItem(HonourRow Row)
{
    public string Context => string.Join(" · ", new[] { Row.What, Row.Team }.Where(s => s.Length > 0));

    public static string Number(double? value) => value is { } v ? v.ToString("0.0", CultureInfo.CurrentCulture) : StatFormat.Missing;

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => $"{Row.Lead}, {Row.Player}, {Context}" +
        (Row.Pts is null ? "" : $", {Number(Row.Pts)} points, {Number(Row.Reb)} rebounds, {Number(Row.Ast)} assists");
}

/// <summary>The season, count or draft year, the player with the award or pick, and their averages.</summary>
public sealed partial class HonourResultRow : UserControl
{
    private const double LeadWidth = 72, NameWidth = 300;

    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(HonourItem), typeof(HonourResultRow), new PropertyMetadata(null, (d, _) => ((HonourResultRow)d).Render()));

    private readonly TextBlock _lead = new() { Width = LeadWidth, VerticalAlignment = VerticalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly Headshot _headshot = new() { Size = 40, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock _context = new() { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock[] _numbers = new TextBlock[3];

    public HonourResultRow()
    {
        var resources = Application.Current.Resources;
        _context.Style = (Style)resources["StatHeaderTextStyle"];
        _context.HorizontalAlignment = HorizontalAlignment.Left;
        Typography.SetNumeralAlignment(_lead, FontNumeralAlignment.Tabular);
        var name = new Grid { ColumnSpacing = 12 };
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) name.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { _name, _context }, Margin = new Thickness(0, 6, 0, 6) };
        Grid.SetColumn(_headshot, 1);
        Grid.SetColumn(text, 2);
        foreach (var child in new UIElement[] { _lead, _headshot, text }) name.Children.Add(child);
        var panel = new StatRowPanel { MinName = NameWidth, MinHeight = 56, Children = { name } };
        for (var i = 0; i < _numbers.Length; i++) panel.Children.Add(_numbers[i] = new TextBlock { Style = (Style)resources["StatNumberTextStyle"] });
        Content = panel;
    }

    public HonourItem? Item { get => (HonourItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    private void Render()
    {
        if (Item is not { Row: var row } item) return;
        _lead.Text = row.Lead;
        _headshot.DisplayName = row.Player;
        _headshot.PlayerId = row.PlayerId;
        _name.Text = row.Player;
        _context.Text = item.Context;
        (_numbers[0].Text, _numbers[1].Text, _numbers[2].Text) = (HonourItem.Number(row.Pts), HonourItem.Number(row.Reb), HonourItem.Number(row.Ast));
        ToolTipService.SetToolTip(_context, _context.Text.Length > 60 ? _context.Text : null);
    }

    public static void FillHeader(StatRowPanel header, HonourShow show)
    {
        var style = (Style)Application.Current.Resources["StatHeaderTextStyle"];
        header.MinName = NameWidth;
        header.Children.Clear();
        var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        name.Children.Add(new TextBlock { Text = show switch { HonourShow.Counts => "Times", HonourShow.Draft => "Draft", _ => "Season" }, Style = style, Width = LeadWidth, HorizontalAlignment = HorizontalAlignment.Left, TextAlignment = TextAlignment.Left });
        name.Children.Add(new TextBlock { Text = "Player", Style = style, HorizontalAlignment = HorizontalAlignment.Left });
        header.Children.Add(name);
        foreach (var stat in new[] { "PTS", "REB", "AST" }) header.Children.Add(new TextBlock { Text = stat, Style = style, HorizontalAlignment = HorizontalAlignment.Right });
    }
}
