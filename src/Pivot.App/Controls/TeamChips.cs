using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>The teams a player had in a season, side by side: each one's logo and abbreviation.</summary>
public sealed partial class TeamChips : UserControl
{
    private readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };

    public TeamChips()
    {
        IsTabStop = false;
        Content = _panel;
        SizeChanged += (_, _) => Fit();
    }

    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(CareerSeasonRow), typeof(TeamChips), new PropertyMetadata(null, (d, _) => ((TeamChips)d).Render()));

    /// <summary>The career row whose teams are shown.</summary>
    public CareerSeasonRow? Row { get => (CareerSeasonRow?)GetValue(RowProperty); set => SetValue(RowProperty, value); }

    private void Render()
    {
        _panel.Children.Clear();
        if (Row is not { } row) return;
        foreach (var team in row.Teams)
            _panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = Gap,
                Children =
                {
                    new TeamLogo { Size = Logo, Season = row.Season, Abbreviation = team.Abbr, TeamId = team.TeamId, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = team.Abbr, VerticalAlignment = VerticalAlignment.Center },
                },
            });
        Fit();
    }

    private const double Logo = 22, Gap = 6, Word = 34; // an abbreviation is about that wide

    /// <summary>A season with several teams shows only their logos where their names don't fit too; the rows below it have those.</summary>
    private void Fit()
    {
        var count = _panel.Children.Count;
        if (count == 0 || ActualWidth <= 0) return;
        var named = count == 1 || count * (Logo + Gap + Word) + (count - 1) * 12 <= ActualWidth;
        _panel.Spacing = named ? 12 : 4;
        foreach (var chip in _panel.Children.OfType<StackPanel>()) chip.Children[1].Visibility = named ? Visibility.Visible : Visibility.Collapsed;
    }
}
