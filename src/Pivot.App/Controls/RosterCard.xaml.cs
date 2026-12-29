using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.App.Views;

namespace Pivot.App.Controls;

/// <summary>
/// A player with a season's averages as a card, on a team's roster and on Saved. It raises <see cref="Open"/> when clicked and
/// <see cref="AddClick"/> from its "+", or with <see cref="ShowStar"/> <see cref="StarClick"/> from the star in that place.
/// </summary>
public sealed partial class RosterCard : UserControl
{
    public static readonly DependencyProperty PlayerProperty = DependencyProperty.Register(
        nameof(Player), typeof(RosterItem), typeof(RosterCard), new PropertyMetadata(null, (d, _) => ((RosterCard)d).Render()));

    public static readonly DependencyProperty ShowStarProperty = DependencyProperty.Register(
        nameof(ShowStar), typeof(bool), typeof(RosterCard), new PropertyMetadata(false, (d, _) => ((RosterCard)d).Render()));

    public RosterCard() => InitializeComponent();

    public RosterItem? Player { get => (RosterItem?)GetValue(PlayerProperty); set => SetValue(PlayerProperty, value); }

    public bool ShowStar { get => (bool)GetValue(ShowStarProperty); set => SetValue(ShowStarProperty, value); }

    public event RoutedEventHandler? Open;

    public event RoutedEventHandler? AddClick;

    public event RoutedEventHandler? StarClick;

    private void Render()
    {
        if (Player is not { } p) return;
        Tile.SetTeam(p.TeamId, p.Season);
        Photo.DisplayName = p.Name;
        Photo.PlayerId = p.PlayerId;
        NameText.Text = p.Name;
        PositionText.Text = p.Caption;
        Injury.Show(p.Injury);
        var played = p.Games != "0";
        Numbers.Visibility = Other.Visibility = played ? Visibility.Visible : Visibility.Collapsed;
        Badge.Score = p.Score;
        (Pts.Text, Reb.Text, Ast.Text) = (p.Pts, p.Reb, p.Ast);
        Other.Text = p.OtherText;
        AutomationProperties.SetName(Root, $"{p.AutomationName}{(p.Injury is { } i ? $", {i.Text.Replace(" \u00b7 ", ", ")}" : "")}, open player page");
        AutomationProperties.SetName(Add, p.AddLabel);
        AutomationProperties.SetName(Star, $"Remove {p.Name} from favourites");
        Add.Visibility = ShowStar ? Visibility.Collapsed : Visibility.Visible;
        Star.Visibility = ShowStar ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Root_Click(object sender, RoutedEventArgs e) => Open?.Invoke(this, e);

    private void Add_Click(object sender, RoutedEventArgs e) => AddClick?.Invoke(this, e);

    private void Star_Click(object sender, RoutedEventArgs e) => StarClick?.Invoke(this, e);
}
