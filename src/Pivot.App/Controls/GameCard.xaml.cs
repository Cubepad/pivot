using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>
/// One game as a card: both teams' logos and names, the score (the winner's in primary text, the loser's in secondary)
/// and the status, over a surface of the two teams' colours (away from the left, home from the right). A sparkline
/// shares the status cell, invisible until the hover preview (<see cref="CardPreview"/>) shows it. <see cref="HighlightBrush"/> outlines the card
/// (a favourite's game). Clicking, Enter or Space raises <see cref="Click"/>.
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

    public static readonly DependencyProperty HighlightBrushProperty = DependencyProperty.Register(
        nameof(HighlightBrush), typeof(Brush), typeof(GameCard), new PropertyMetadata(null, (d, _) => ((GameCard)d).ApplyHighlight()));

    private readonly CardPreview _preview;

    public GameCard()
    {
        InitializeComponent();
        _preview = new CardPreview(this, CardRoot, StatusText, FlowSparkline, () => Game, id => FlowWanted?.Invoke(this, id));
        // The surface repaints itself on a theme change; the highlight is the page's per-theme brush, set again by it.
        ActualThemeChanged += (_, _) =>
        {
            ApplySurface();
            ApplyHighlight();
        };
    }

    /// <summary>The game shown.</summary>
    public GameListItem? Game { get => (GameListItem?)GetValue(GameProperty); set => SetValue(GameProperty, value); }

    /// <summary>The outline colour, or null for the card's normal border.</summary>
    public Brush? HighlightBrush { get => (Brush?)GetValue(HighlightBrushProperty); set => SetValue(HighlightBrushProperty, value); }

    /// <summary>Raised by the inner card on a click, Enter or Space.</summary>
    public event RoutedEventHandler? Click;

    /// <summary>
    /// Raised with the game id when the hover preview wants a flow the game doesn't have. The page fetches it; the card
    /// grows when its <see cref="Game"/> comes back with one, if the pointer or focus is still on it.
    /// </summary>
    public event EventHandler<string>? FlowWanted;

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

        // An unplayed game shows no scores, only the "@".
        var played = g.Played && g.AwayPts != null && g.HomePts != null;
        AwayScore.Text = played ? g.AwayPts!.Value.ToString(CultureInfo.InvariantCulture) : "";
        HomeScore.Text = played ? g.HomePts!.Value.ToString(CultureInfo.InvariantCulture) : "";
        var winner = g.Winner;
        AwayScore.Style = Resource(winner == GameSide.Home ? "LoserScoreStyle" : "WinnerScoreStyle");
        HomeScore.Style = Resource(winner == GameSide.Away ? "LoserScoreStyle" : "WinnerScoreStyle");
        AwayName.Style = Resource(winner == GameSide.Home ? "LoserNameStyle" : "WinnerNameStyle");
        HomeName.Style = Resource(winner == GameSide.Away ? "LoserNameStyle" : "WinnerNameStyle");
        StatusText.Text = g.Status;

        FlowSparkline.HomeTeamId = g.HomeTeamId;
        FlowSparkline.AwayTeamId = g.AwayTeamId;
        FlowSparkline.Season = g.Season;
        FlowSparkline.HomeAbbr = g.HomeAbbr;
        FlowSparkline.AwayAbbr = g.AwayAbbr;
        FlowSparkline.Points = g.Sparkline;

        AutomationProperties.SetName(CardRoot, GameRows.AccessibleName(g));
        ApplySurface();
    }

    private Style Resource(string key) => (Style)Resources[key];

    private void ApplySurface()
    {
        if (Game is { } g) Surface.SetGame(g.HomeTeamId, g.AwayTeamId, g.Season);
        else Surface.Clear();
    }

    private void ApplyHighlight()
    {
        if (HighlightBrush is { } brush)
        {
            CardRoot.BorderBrush = brush;
            CardRoot.BorderThickness = new Thickness(2);
        }
        else
        {
            CardRoot.ClearValue(Control.BorderBrushProperty); // back to the card style's own border
            CardRoot.ClearValue(Control.BorderThicknessProperty);
        }
    }
}
