using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.App.Views;

namespace Pivot.App.Controls;

/// <summary>A player on a team's roster as a card. It raises <see cref="Open"/> when clicked and <see cref="AddClick"/> from its "+".</summary>
public sealed partial class RosterCard : UserControl
{
    public static readonly DependencyProperty PlayerProperty = DependencyProperty.Register(
        nameof(Player), typeof(RosterItem), typeof(RosterCard), new PropertyMetadata(null, (d, _) => ((RosterCard)d).Render()));

    public RosterCard() => InitializeComponent();

    public RosterItem? Player { get => (RosterItem?)GetValue(PlayerProperty); set => SetValue(PlayerProperty, value); }

    public event RoutedEventHandler? Open;

    public event RoutedEventHandler? AddClick;

    private void Render()
    {
        if (Player is not { } p) return;
        Tile.SetTeam(p.TeamId, p.Season);
        Photo.DisplayName = p.Name;
        Photo.PlayerId = p.PlayerId;
        NameText.Text = p.Name;
        PositionText.Text = p.PositionAndGames;
        Badge.Score = p.Score;
        (Pts.Text, Reb.Text, Ast.Text) = (p.Pts, p.Reb, p.Ast);
        Other.Text = p.OtherText;
        AutomationProperties.SetName(Root, $"{p.AutomationName}, open player page");
        AutomationProperties.SetName(Add, p.AddLabel);
    }

    private void Root_Click(object sender, RoutedEventArgs e) => Open?.Invoke(this, e);

    private void Add_Click(object sender, RoutedEventArgs e) => AddClick?.Invoke(this, e);
}
