using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;
using Windows.UI;

namespace Pivot.App.Controls;

/// <summary>
/// One day of a <see cref="TeamCalendar"/>: just its number, or the team's game with the opponent, the score and a W or
/// L (the tip-off time or status for a game still to come). A played game opens the same preview as a game card.
/// </summary>
public sealed partial class CalendarDay : UserControl
{
    private static readonly SolidColorBrush Won = new(Color.FromArgb(255, 0x10, 0x7C, 0x10)), Lost = new(Color.FromArgb(255, 0xC4, 0x2B, 0x1C));

    private readonly CardPreview _preview;
    private readonly Action<string> _open;

    /// <param name="inMonth">False for the neighbouring months' days that fill the first and last week.</param>
    /// <param name="open">Opens a game by its id.</param>
    public CalendarDay(DateOnly date, bool inMonth, bool today, Func<string, Task<bool>> requestFlow, Action<string> open)
    {
        InitializeComponent();
        (Date, _open) = (date, open);
        _preview = new CardPreview(this, GameDay, () => Item?.Game, requestFlow, Open);
        EmptyNumber.Text = GameNumber.Text = inMonth ? date.Day.ToString(CultureInfo.InvariantCulture) : "";
        EmptyDay.Opacity = inMonth ? 1 : 0.35;
        TodayRing.Visibility = today ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAccessibilityView(EmptyDay, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
    }

    public DateOnly Date { get; }

    public CalendarGame? Item { get; private set; }

    /// <summary>Shows a game, or the same game with more known about it (an open preview then fills in).</summary>
    public void Show(CalendarGame item)
    {
        var (previous, g) = (Item, item.Game);
        Item = item;
        EmptyDay.Visibility = Visibility.Collapsed;
        GameDay.Visibility = Visibility.Visible;
        Surface.SetDay(item.OppTeamId, g.Season);
        (Logo.TeamId, Logo.Season, Logo.Abbreviation) = (item.OppTeamId, g.Season, item.OppAbbr);
        MatchupText.Text = item.Matchup;
        MainText.Text = item.Score.Length > 0 ? item.Score : g.Status;
        TagText.Text = g.Label;
        Chip.Visibility = item.Won is null ? Visibility.Collapsed : Visibility.Visible;
        Chip.Background = item.Won == true ? Won : Lost;
        ChipText.Text = item.Won == true ? "W" : "L";

        AutomationProperties.SetName(GameDay, $"{item.Date.ToString("ddd d MMM", CultureInfo.InvariantCulture)}, {GameRows.AccessibleName(g)}");
        // A game without a preview says where it is played instead.
        ToolTipService.SetToolTip(GameDay, GameRows.CanPreview(g) || g.Arena.Length == 0 ? null : g.Arena);
        _preview.OnGameChanged(previous?.Game, g);
    }

    /// <summary>Fits the contents to the day's size.</summary>
    public void SetSize(double width, double height)
    {
        Height = height;
        var large = width >= 160 && height >= 96;
        var small = width < 100;
        var tight = width < 78; // no room for a logo beside the score
        GameDay.Padding = large ? new Thickness(10, 7, 10, 7) : tight ? new Thickness(4, 6, 4, 6) : new Thickness(6);
        MatchPanel.Spacing = large ? 8 : small ? 4 : 5;
        Logo.Size = large ? 48 : small ? 22 : 28;
        Logo.Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
        MainText.FontSize = large ? 20 : tight ? 11 : small ? 12 : 14;
        MatchupText.FontSize = tight ? 11 : 12;
        DayRow.ColumnSpacing = tight ? 2 : 8;
        TagText.Visibility = width >= 130 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Open()
    {
        if (Item is { } item) _open(item.Game.GameId);
    }

    private void GameDay_Click(object sender, RoutedEventArgs e)
    {
        _preview.OnClick();
        Open();
    }
}
