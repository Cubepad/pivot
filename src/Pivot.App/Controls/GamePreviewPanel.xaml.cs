using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Games;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>The large hover preview of a game: score, game flow, quarter scores and each team's top scorer.</summary>
public sealed partial class GamePreviewPanel : UserControl
{
    public const string NoFlowText = "Game flow isn't available right now";

    public GamePreviewPanel() => InitializeComponent();

    /// <param name="loading">The flow is being downloaded: a missing one shows a progress ring, not a message.</param>
    public void Show(GameListItem g, GamePreview preview, bool loading)
    {
        Surface.SetGame(g.HomeTeamId, g.AwayTeamId, g.Season);
        LabelText.Text = g.LabelDetail.Length > 0 ? $"{g.Label} \u00b7 {g.LabelDetail}" : g.Label;
        LabelText.Visibility = g.Label.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        (AwayLogo.TeamId, AwayLogo.Season, AwayLogo.Abbreviation) = (g.AwayTeamId, g.Season, g.AwayAbbr);
        (HomeLogo.TeamId, HomeLogo.Season, HomeLogo.Abbreviation) = (g.HomeTeamId, g.Season, g.HomeAbbr);
        AwayName.Text = g.AwayAbbr;
        HomeName.Text = g.HomeAbbr;
        ScoreText.Text = $"{g.AwayPts} \u2013 {g.HomePts}";
        StatusText.Text = g.Arena.Length > 0 ? $"{g.Status} \u00b7 {g.Arena}" : g.Status;

        (Chart.HomeTeamId, Chart.AwayTeamId, Chart.Season) = (g.HomeTeamId, g.AwayTeamId, g.Season);
        (Chart.HomeAbbr, Chart.AwayAbbr) = (g.HomeAbbr, g.AwayAbbr);
        Chart.Summary = preview.Summary;
        Chart.Flow = preview.Flow;
        Chart.Visibility = preview.Flow != null ? Visibility.Visible : Visibility.Collapsed;
        Ring.IsActive = preview.Flow == null && loading;
        MessageText.Text = NoFlowText;
        MessageText.Visibility = preview.Flow == null && !loading ? Visibility.Visible : Visibility.Collapsed;

        if (preview.Summary is { } summary)
            Quarters.Show(new LineScoreTeam(g.AwayTeamId, g.AwayAbbr, g.AwayName, g.AwayPts),
                new LineScoreTeam(g.HomeTeamId, g.HomeAbbr, g.HomeName, g.HomePts), g.Season, summary.LineScore);
        Quarters.Visibility = preview.Summary != null ? Visibility.Visible : Visibility.Collapsed;

        ShowTop(preview.Away, AwayTop, AwayShot, AwayTopName, AwayTopLine, AwayTopScore);
        ShowTop(preview.Home, HomeTop, HomeShot, HomeTopName, HomeTopLine, HomeTopScore);
    }

    public static string StatLine(TopPlayer p) => $"{p.Pts} PTS" + (p.Reb is null ? "" : $" \u00b7 {p.Reb} REB") + (p.Ast is null ? "" : $" \u00b7 {p.Ast} AST");

    private static void ShowTop(TopPlayer? player, UIElement block, Headshot shot, TextBlock name, TextBlock line, ScoreBadge score)
    {
        block.Visibility = player != null ? Visibility.Visible : Visibility.Collapsed;
        if (player == null) return;
        shot.DisplayName = player.Name;
        shot.PlayerId = player.PlayerId;
        name.Text = player.Name;
        line.Text = StatLine(player);
        score.Score = player.Score ?? double.NaN;
    }
}
