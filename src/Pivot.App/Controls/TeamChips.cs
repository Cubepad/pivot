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
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    new TeamLogo { Size = 22, Season = row.Season, Abbreviation = team.Abbr, TeamId = team.TeamId, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = team.Abbr, VerticalAlignment = VerticalAlignment.Center },
                },
            });
    }
}
