using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Games;
using Pivot.Core.Live;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>A preview's request for a game flow. The page sets <see cref="Result"/> to its fetch: true when the game now has one.</summary>
public sealed class FlowWantedEventArgs(string gameId) : EventArgs
{
    public string GameId { get; } = gameId;
    public Task<bool> Result { get; set; } = Task.FromResult(false);
}

/// <summary>
/// One game as a card: both teams' logos and names, the score (the winner's in primary text, the loser's in secondary)
/// and the status, over a surface of the two teams' colours (away from the left, home from the right). A game still to
/// come has its tip-off time in the score's place. A special game's label runs across the top, and a favourite has a star by its name.
/// Hovering opens a <see cref="CardPreview"/>. Clicking, Enter or Space raises <see cref="Click"/>.
/// </summary>
public sealed partial class GameCard : UserControl
{
    public static readonly DependencyProperty GameProperty = DependencyProperty.Register(
        nameof(Game), typeof(GameListItem), typeof(GameCard), new PropertyMetadata(null, (d, e) =>
        {
            var card = (GameCard)d;
            card.Apply();
            card._preview.OnGameChanged((GameListItem?)e.OldValue, (GameListItem?)e.NewValue);
        }));

    private readonly CardPreview _preview;

    public GameCard()
    {
        InitializeComponent();
        _preview = new CardPreview(this, CardRoot, () => Game, RequestFlow, () => Click?.Invoke(this, new RoutedEventArgs()));
    }

    /// <summary>The game shown.</summary>
    public GameListItem? Game { get => (GameListItem?)GetValue(GameProperty); set => SetValue(GameProperty, value); }

    /// <summary>Raised by the inner card on a click, Enter or Space.</summary>
    public event RoutedEventHandler? Click;

    /// <summary>
    /// Raised with the game id when the hover preview wants a flow the game doesn't have. The page fetches it and
    /// updates <see cref="Game"/>; the open preview then fills in.
    /// </summary>
    public event EventHandler<FlowWantedEventArgs>? FlowWanted;

    private Task<bool> RequestFlow(string gameId)
    {
        var args = new FlowWantedEventArgs(gameId);
        FlowWanted?.Invoke(this, args);
        return args.Result;
    }

    private void Card_Click(object sender, RoutedEventArgs e)
    {
        _preview.OnClick();
        Click?.Invoke(this, e);
    }

    private void Apply()
    {
        if (Game is not { } g)
        {
            Surface.Clear();
            return;
        }
        AwayLogo.TeamId = g.AwayTeamId;
        AwayLogo.Season = g.Season;
        AwayLogo.Abbreviation = g.AwayAbbr;
        HomeLogo.TeamId = g.HomeTeamId;
        HomeLogo.Season = g.Season;
        HomeLogo.Abbreviation = g.HomeAbbr;
        AwayName.Text = string.IsNullOrEmpty(g.AwayName) ? g.AwayAbbr : g.AwayName;
        HomeName.Text = string.IsNullOrEmpty(g.HomeName) ? g.HomeAbbr : g.HomeName;

        AwayStar.Visibility = Shown(g.AwayFavourite);
        HomeStar.Visibility = Shown(g.HomeFavourite);
        AwayRecord.Text = g.AwayRecord;
        HomeRecord.Text = g.HomeRecord;
        Records.Visibility = Shown(g.AwayRecord.Length > 0 || g.HomeRecord.Length > 0);

        // Without a score there is one thing to say: when it starts, or why it doesn't. The day goes underneath.
        var scored = g.ShownAwayPts != null && g.ShownHomePts != null;
        ScorePanel.Visibility = Shown(scored);
        TimeText.Visibility = Shown(!scored);
        TimeText.Text = g.TipOff.Length > 0 ? g.TipOff : g.Live?.Text ?? GameRows.StatusWithoutDay(g);
        AwayScore.Text = g.ShownAwayPts?.ToString(CultureInfo.InvariantCulture) ?? "";
        HomeScore.Text = g.ShownHomePts?.ToString(CultureInfo.InvariantCulture) ?? "";
        var winner = g.Winner;
        AwayScore.Style = Resource(winner == GameSide.Home ? "LoserScoreStyle" : "WinnerScoreStyle");
        HomeScore.Style = Resource(winner == GameSide.Away ? "LoserScoreStyle" : "WinnerScoreStyle");
        AwayName.Style = Resource(winner == GameSide.Home ? "LoserNameStyle" : "WinnerNameStyle");
        HomeName.Style = Resource(winner == GameSide.Away ? "LoserNameStyle" : "WinnerNameStyle");
        StatusText.Text = scored ? g.ShownStatus : g.Day;
        StatusPanel.Visibility = Shown(StatusText.Text.Length > 0);
        StatusText.Style = Resource(g.IsUnderWay ? "LiveStatusStyle" : "StatusStyle");
        LiveDot.Visibility = g.IsUnderWay ? Visibility.Visible : Visibility.Collapsed;
        ExcitementPanel.Visibility = Shown(scored && g.Excitement != null);
        if (g.Excitement is { } excitement)
        {
            ExcitementText.Text = excitement.ToString(CultureInfo.InvariantCulture);
            ExcitementText.Style = Resource(excitement >= Excitement.High ? "HighExcitementStyle" : "StatusStyle");
            ToolTipService.SetToolTip(ExcitementPanel, Excitement.Meaning(excitement));
        }
        LabelText.Text = g.LabelDetail.Length > 0 ? $"{g.Label} \u00b7 {g.LabelDetail}" : g.Label;
        LabelText.Visibility = g.Label.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PopOut.GameId = g.GameId;
        PopOut.Visibility = Shown(ScorePopups.CanFollow(g, DateTimeOffset.UtcNow));
        LabelText.Margin = PopOut.Visibility == Visibility.Visible ? new Thickness(20, 0, 20, 0) : new Thickness(0); // clear of it
        BestPanel.Visibility = g.Best != null ? Visibility.Visible : Visibility.Collapsed;
        BestName.Text = g.Best?.Name ?? "";
        BestBadge.Key = g.GameId;
        BestBadge.Score = g.Best?.Score ?? double.NaN;

        AutomationProperties.SetName(CardRoot, GameRows.AccessibleName(g));
        ApplySurface();
    }

    private static Visibility Shown(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private Style Resource(string key) => (Style)Resources[key];

    private void ApplySurface()
    {
        if (Game is { } g) Surface.SetGame(g.HomeTeamId, g.AwayTeamId, g.Season);
        else Surface.Clear();
    }
}
