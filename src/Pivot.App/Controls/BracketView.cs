using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Playoffs;

namespace Pivot.App.Controls;

/// <summary>
/// A playoff bracket. With room, the West runs in from the left and the East from the right to the Finals in the middle,
/// joined by lines; in a narrow window it is a list by round, the Finals first.
/// </summary>
public sealed partial class BracketView : UserControl
{
    /// <summary>The least width for the two-sided bracket: seven cards of about 118 and the lines between them.</summary>
    public const double WideFrom = 960;

    private const double Gap = 24;
    private readonly Grid _root = new();
    private readonly List<SeriesCard> _cards = new();
    private PlayoffBracket? _bracket;
    private PlayoffSeries? _selected;
    private bool? _wide;

    public BracketView()
    {
        IsTabStop = false;
        Content = _root;
        SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= WideFrom;
            if (_bracket is not null && wide != _wide) Build(wide);
        };
    }

    /// <summary>Raised with the series the user picked.</summary>
    public event EventHandler<PlayoffSeries>? Open;

    public void Show(PlayoffBracket? bracket)
    {
        _bracket = bracket;
        if (ActualWidth > 0) Build(ActualWidth >= WideFrom); // otherwise the first SizeChanged builds it
        else _wide = null;
    }

    public void Select(PlayoffSeries? series)
    {
        _selected = series;
        foreach (var card in _cards)
            card.SetSelected(series is not null && card.Series is { } s && (s.Round, s.Conference, s.Slot) == (series.Round, series.Conference, series.Slot));
    }

    private void Build(bool wide)
    {
        _wide = wide;
        _root.Children.Clear();
        _root.ColumnDefinitions.Clear();
        _root.RowDefinitions.Clear();
        _cards.Clear();
        if (_bracket is null) return;
        if (wide) BuildWide(_bracket);
        else BuildList(_bracket);
        Select(_selected);
    }

    private SeriesCard CardFor(PlayoffSeries series, bool names)
    {
        var card = new SeriesCard();
        card.Show(series, names);
        card.Open += (_, s) => Open?.Invoke(this, s);
        _cards.Add(card);
        return card;
    }

    private static T Styled<T>(T element, string style) where T : FrameworkElement
    {
        element.Style = (Style)Application.Current.Resources[style];
        return element;
    }

    // ---- The bracket ----

    private void BuildWide(PlayoffBracket b)
    {
        // Cards in columns 0, 2, 4 … 12 with the lines between them; a heading row and eight rows, so that a card two, four
        // or eight rows tall is centred on the two that lead to it.
        for (var c = 0; c < 13; c++)
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = c % 2 == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(Gap) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var r = 0; r < 8; r++) _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(47) });

        foreach (var (conference, left) in new[] { ("West", true), ("East", false) })
        {
            for (var round = 0; round < 3; round++)
            {
                var column = left ? 2 * round : 12 - 2 * round;
                Heading(round == 0 ? conference : round == 1 ? "Semifinals" : "Conference final", column, round == 0);
                var tall = 2 << round;
                foreach (var s in b.Series.Where(s => s.Conference == conference && s.Round == round))
                    Put(CardFor(s, names: false), 1 + s.Slot * tall, column, tall).VerticalAlignment = VerticalAlignment.Center;

                // From this round's pairs to the next: a bracket shape, then a line on to the winner's card.
                var gap = left ? column + 1 : column - 1;
                for (var pair = 0; round < 2 && pair < (round == 0 ? 2 : 1); pair++)
                {
                    var from = 1 + pair * 2 * tall + tall / 2;
                    Elbow(from, gap, tall, left);
                    Line(from, gap, tall, left);
                }
                if (round == 2) Line(1, gap, 8, null);
            }
        }

        Heading("NBA Finals", 6, true);
        Put(CardFor(b.Final, names: false), 1, 6, 8).VerticalAlignment = VerticalAlignment.Center;
        if (b.Champion is { } champion)
        {
            var logo = new TeamLogo { Size = 72, HorizontalAlignment = HorizontalAlignment.Center, Season = b.Season, Abbreviation = champion.Abbr, TeamId = champion.TeamId };
            var text = Styled(new TextBlock { Text = "Champions", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) }, "StatHeaderTextStyle");
            text.HorizontalAlignment = HorizontalAlignment.Center;
            Put(new StackPanel { Children = { logo, text }, HorizontalAlignment = HorizontalAlignment.Center }, 1, 6, 3).VerticalAlignment = VerticalAlignment.Center;
        }
    }

    private T Put<T>(T element, int row, int column, int tall) where T : FrameworkElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetRowSpan(element, tall);
        _root.Children.Add(element);
        return element;
    }

    private void Heading(string text, int column, bool strong)
    {
        var heading = Styled(new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 8), TextTrimming = TextTrimming.CharacterEllipsis },
            strong ? "BodyStrongTextBlockStyle" : "StatHeaderTextStyle");
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        heading.VerticalAlignment = VerticalAlignment.Bottom;
        Put(heading, 0, column, 1);
    }

    private static Border Drawn(Thickness edges, CornerRadius corner) => new()
    {
        Style = (Style)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Border'><Setter Property='BorderBrush' Value='{ThemeResource ControlStrongStrokeColorDefaultBrush}'/><Setter Property='Opacity' Value='0.5'/></Style>"),
        BorderThickness = edges, CornerRadius = corner, IsHitTestVisible = false,
    };

    private void Elbow(int row, int column, int tall, bool left) =>
        Put(Drawn(left ? new Thickness(0, 1, 1, 1) : new Thickness(1, 1, 0, 1), left ? new CornerRadius(0, 4, 4, 0) : new CornerRadius(4, 0, 0, 4)), row, column, tall)
            .Margin = left ? new Thickness(0, 0, Gap / 2, 0) : new Thickness(Gap / 2, 0, 0, 0);

    /// <summary>A line across the half of a gap next to the later round, or the whole gap when <paramref name="left"/> is null.</summary>
    private void Line(int row, int column, int tall, bool? left)
    {
        var line = Put(Drawn(new Thickness(0, 1, 0, 0), default), row, column, tall);
        line.Height = 1;
        line.VerticalAlignment = VerticalAlignment.Center;
        line.Margin = left switch { true => new Thickness(Gap / 2, 0, 0, 0), false => new Thickness(0, 0, Gap / 2, 0), _ => default };
    }

    // ---- The list ----

    private void BuildList(PlayoffBracket b)
    {
        var list = new StackPanel { Spacing = 24 };
        var groups = b.Projected ? b.Series.Where(s => s.Round == 0) : b.Series.Where(s => s.Top is not null || s.Bottom is not null);
        foreach (var group in groups.GroupBy(s => (s.Round, s.Conference)).OrderByDescending(g => g.Key.Round).ThenByDescending(g => g.Key.Conference))
        {
            var section = new StackPanel { Spacing = 8 };
            section.Children.Add(Styled(new TextBlock { Text = group.First().Title }, "BodyStrongTextBlockStyle"));
            var cards = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
            var columns = ActualWidth >= 560 && group.Count() > 1 ? 2 : 1;
            for (var c = 0; c < columns; c++) cards.ColumnDefinitions.Add(new ColumnDefinition());
            var i = 0;
            foreach (var s in group.OrderBy(s => s.Slot))
            {
                if (i % columns == 0) cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var card = CardFor(s, names: true);
                Grid.SetRow(card, i / columns);
                Grid.SetColumn(card, i++ % columns);
                cards.Children.Add(card);
            }
            section.Children.Add(cards);
            list.Children.Add(section);
        }
        _root.Children.Add(list);
    }
}
