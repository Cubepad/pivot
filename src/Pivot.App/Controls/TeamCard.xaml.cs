using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>What a <see cref="TeamCard"/> shows: a team in a season.</summary>
public sealed record TeamCardItem(TeamListItem Team, string Season)
{
    public override string ToString() =>
        $"{Team.Name}, {Team.RecordText}" + (Team.PlaceText.Length > 0 ? $", {Team.PlaceText}" : "") + (Team.IsFavourite ? ", favourite" : "");
}

/// <summary>A team's card on the Teams and Saved pages. The page decides what a click and the star do.</summary>
public sealed partial class TeamCard : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(TeamCardItem), typeof(TeamCard), new PropertyMetadata(null, (d, _) => ((TeamCard)d).Render()));

    public TeamCard() => InitializeComponent();

    /// <summary>Setting a changed item updates the card in place: nothing is rebuilt and focus stays where it is.</summary>
    public TeamCardItem? Item { get => (TeamCardItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    public event RoutedEventHandler? Click;
    public event RoutedEventHandler? StarClick;

    private void Render()
    {
        if (Item is not { } item) return;
        var team = item.Team;
        Backdrop.SetTeam(team.TeamId, item.Season, team.Abbr);
        (Logo.Abbreviation, Logo.Season, Logo.TeamId) = (team.Abbr, item.Season, team.TeamId);
        NameText.Text = team.Name;
        RecordText.Text = team.RecordText.Replace('-', '\u2013');
        PlaceText.Text = team.PlaceText;
        PlaceText.Visibility = team.PlaceText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Streak.Streak = team.Streak;
        Outline.Visibility = team.IsFavourite ? Visibility.Collapsed : Visibility.Visible;
        Filled.Visibility = team.IsFavourite ? Visibility.Visible : Visibility.Collapsed;
        var star = team.IsFavourite ? "Remove from favourites" : "Add to favourites";
        ToolTipService.SetToolTip(Star, star);
        AutomationProperties.SetName(Star, star);
        AutomationProperties.SetName(Root, $"{item}, open team page");
    }

    private void Root_Click(object sender, RoutedEventArgs e) => Click?.Invoke(this, e);

    private void Star_Click(object sender, RoutedEventArgs e) => StarClick?.Invoke(this, e);
}
