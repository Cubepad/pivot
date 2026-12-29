using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>What the Game page shows before a game: both teams' form, players to watch and injuries, how their stats compare, and their earlier meetings.</summary>
public sealed partial class MatchupView : UserControl
{
    private MatchupPreview? _shown;
    private ElementTheme _theme;

    public MatchupView() => InitializeComponent();

    public static Visibility Any(int count) => count > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <param name="theme">The team colours are picked for it.</param>
    public void Show(MatchupPreview preview, GameSummary game, ElementTheme theme)
    {
        if (ReferenceEquals(preview, _shown) && theme == _theme) return;
        (_shown, _theme) = (preview, theme);
        (AwayTeam.Content, HomeTeam.Content) = (preview.Away, preview.Home);
        foreach (var (logo, text, team) in new[] { (AwayLogo, AwayText, preview.Away), (HomeLogo, HomeText, preview.Home) })
        {
            (logo.TeamId, logo.Season, logo.Abbreviation) = (team.TeamId, team.Season, team.Abbreviation);
            text.Text = team.Abbreviation;
        }

        StatsCard.Visibility = Any(preview.Stats.Count);
        StatsNote.Text = preview.StatsNote.Length > 0 ? preview.StatsNote : "Per game, with the place in the NBA";
        var (home, away) = TeamBrushes.ForGame(game.HomeTeamId, game.AwayTeamId, game.Season, theme);
        CompareSide Side(GameTeamStat s, GameSide side)
        {
            var (team, text, place, brush) = side == GameSide.Away ? (preview.Away.Name, s.Away, s.AwayNote, away) : (preview.Home.Name, s.Home, s.HomeNote, home);
            return new CompareSide(text, $"{team} {s.Label}: {text}, {place}", brush, s.Better == side, s.Better is null, place);
        }
        StatsRepeater.ItemsSource = preview.Stats.Select(s => new CompareRowItem(s.Label, new[] { Side(s, GameSide.Away), Side(s, GameSide.Home) })).ToList();

        MeetingsText.Text = preview.MeetingsText;
        MeetingsRepeater.ItemsSource = preview.Meetings;
    }

    private static Navigator Navigator => ((App)Application.Current).Services.GetRequiredService<Navigator>();

    private void Player_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int id }) Navigator.Go("Player", id);
    }

    private void Meeting_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) Navigator.Go("Game", id);
    }
}
