using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.App.Views;

namespace Pivot.App.Controls;

/// <summary>One compared player: photo, team, season picker and average performance score, in the player's colour.</summary>
public sealed partial class ComparePlayerCard : UserControl
{
    private ChipItem? _item;
    private bool _filling; // the picker is being filled from code: its selection events are not choices

    public ComparePlayerCard() => InitializeComponent();

    public event EventHandler<int>? Opened;
    public event EventHandler<int>? Removed;
    public event EventHandler<(int PlayerId, string Season)>? SeasonPicked;

    /// <summary>Shows a player, touching only what changed, so an open season picker keeps its focus.</summary>
    public void Show(ChipItem item)
    {
        var before = _item;
        _item = item;
        Strip.Background = Tint.Background = item.Brush;
        Photo.DisplayName = item.Name;
        Photo.PlayerId = item.PlayerId;
        NameText.Text = item.Name;
        ToolTipService.SetToolTip(NameText, item.Name);
        Logo.Visibility = item.Team.TeamId == 0 ? Visibility.Collapsed : Visibility.Visible;
        Logo.Season = item.Team.Season;
        Logo.Abbreviation = item.Team.Abbreviation;
        Logo.TeamId = item.Team.TeamId;
        TeamText.Text = item.Team.Abbreviation.Length > 0 ? $"{item.Team.Abbreviation} \u00b7 {item.Years}" : item.Years;
        Badge.Score = item.Score;
        LeadsText.Text = item.LeadsText;
        SeasonBox.Visibility = item.PickSeason ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(SeasonBox, $"{item.Name} season");
        AutomationProperties.SetName(RemoveButton, $"Remove {item.Name}");
        _filling = true;
        try
        {
            if (before is null || !before.Seasons.SequenceEqual(item.Seasons)) SeasonBox.ItemsSource = item.Seasons;
            // A player with no Regular Season games has an empty list: the placeholder still names their season.
            SeasonBox.PlaceholderText = item.Season;
            SeasonBox.SelectedItem = item.Seasons.Contains(item.Season) ? item.Season : null;
        }
        finally { _filling = false; }
    }

    private void SeasonBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && _item is { } item && SeasonBox.SelectedItem is string season && season != item.Season) SeasonPicked?.Invoke(this, (item.PlayerId, season));
    }

    private void Name_Click(object sender, RoutedEventArgs e)
    {
        if (_item is { } item) Opened?.Invoke(this, item.PlayerId);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_item is { } item) Removed?.Invoke(this, item.PlayerId);
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        Photo.Size = e.NewSize.Width < 340 ? 48 : 80;
        LeadsText.Visibility = e.NewSize.Width < 440 ? Visibility.Collapsed : Visibility.Visible;
    }
}
