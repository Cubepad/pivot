using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Playoffs;

namespace Pivot.App.Controls;

/// <summary>One series of a playoff bracket. A series without both teams yet can't be opened.</summary>
public sealed partial class SeriesCard : UserControl
{
    public SeriesCard() => InitializeComponent();

    public PlayoffSeries? Series { get; private set; }

    /// <summary>Raised when a series with two teams is clicked.</summary>
    public event EventHandler<PlayoffSeries>? Open;

    /// <param name="fullNames">Full team names, where there is room, rather than abbreviations.</param>
    public void Show(PlayoffSeries series, bool fullNames)
    {
        Series = series;
        Fill(series, series.Top, series.TopWins, TopSeed, TopLogo, TopName, TopWins, fullNames);
        Fill(series, series.Bottom, series.BottomWins, BottomSeed, BottomLogo, BottomName, BottomWins, fullNames);
        SeedColumn.Width = new GridLength(series.Top?.Seed is null && series.Bottom?.Seed is null && series.Top is not null ? 0 : 10); // old playoffs show no seeds
        var known = series is { Top: not null, Bottom: not null };
        Root.IsClickable = known;
        AutomationProperties.SetName(Root, $"{series.Title}: {series.Summary(names: true)}" + (known ? ", show the series" : ""));
        ToolTipService.SetToolTip(Root, known ? series.Summary(names: true) : null);
    }

    public void SetSelected(bool selected) => Ring.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;

    private static void Fill(PlayoffSeries series, PlayoffTeam? team, int wins, TextBlock seed, TeamLogo logo, TextBlock name, TextBlock won, bool fullNames)
    {
        seed.Text = team?.Seed?.ToString(CultureInfo.CurrentCulture) ?? "";
        logo.Visibility = team is null ? Visibility.Collapsed : Visibility.Visible;
        if (team is not null) (logo.Abbreviation, logo.Season, logo.TeamId) = (team.Abbr, series.Season, team.TeamId);
        name.Text = team is null ? "TBD" : fullNames ? team.Name : team.Abbr;
        won.Text = series.Games.Count > 0 ? wins.ToString(CultureInfo.CurrentCulture) : "";
        var winner = team is not null && series.Winner == team;
        name.FontWeight = won.FontWeight = winner ? FontWeights.SemiBold : FontWeights.Normal;
        var opacity = team is null ? 0.5 : series.Winner is not null && !winner ? 0.6 : 1;
        name.Opacity = won.Opacity = logo.Opacity = opacity;
    }

    private void Root_Click(object sender, RoutedEventArgs e)
    {
        if (Series is { } s) Open?.Invoke(this, s);
    }
}
