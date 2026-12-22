using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.App.Views;
using Pivot.Core.StatSearch;

namespace Pivot.App.Controls;

/// <summary>A record on the advanced search page: what it is, who holds it and the number. A milestone shows how many reached it.</summary>
public sealed partial class RecordCard : UserControl
{
    public RecordCard(RecordPick pick)
    {
        InitializeComponent();
        TitleText.Text = pick.Title;
        Picture.Visibility = pick.Counts ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(Root, $"{pick.Title}, see the whole list");
    }

    public event RoutedEventHandler? Click;

    public void Show(RecordHolder h)
    {
        if (h.Pick.Counts)
        {
            // The title is what was reached, so it stands where a holder's name would.
            var single = h.Query.Show == StatShow.Games;
            NameText.Text = h.Pick.Title;
            TitleText.Visibility = Visibility.Collapsed;
            ContextText.Text = h.Total == 0 ? "Nobody yet" : single ? $"{Many(h.Total, "game")} by {Many(h.Subjects, "player")}" : Many(h.Subjects, "player");
            ValueText.Text = h.Total.ToString("N0", CultureInfo.CurrentCulture);
        }
        else if (h.Row is { } row)
        {
            var player = row.PlayerId != 0;
            Tile.SetTeam(row.TeamId, row.Season);
            if (player) (Photo.DisplayName, Photo.PlayerId) = (row.Name, row.PlayerId);
            else (Logo.Abbreviation, Logo.Season, Logo.TeamId) = (row.TeamAbbr, row.Season, row.TeamId);
            Photo.Visibility = player ? Visibility.Visible : Visibility.Collapsed;
            Logo.Visibility = player ? Visibility.Collapsed : Visibility.Visible;
            NameText.Text = row.Name;
            ContextText.Text = new StatResultItem(row, h.Query, [], new HashSet<string>()).Context;
            var value = row.Values.GetValueOrDefault(h.Query.Sort);
            var score = h.Query.Sort == StatNames.Score;
            Badge.Visibility = score ? Visibility.Visible : Visibility.Collapsed;
            Badge.IsAverage = h.Query.Show != StatShow.Games;
            if (score) Badge.Score = value ?? double.NaN;
            else ValueText.Text = value is >= 1000 and { } big ? big.ToString("N0", CultureInfo.CurrentCulture) : StatNames.Cell(h.Query.Sort, value, h.Query.Show);
        }
        else NameText.Text = "Nobody yet";
        AutomationProperties.SetName(Root, $"{h.Pick.Title}: {string.Join(", ", new[] { h.Pick.Counts ? "" : NameText.Text, ValueText.Text, ContextText.Text }.Where(s => s.Length > 0))}, see the whole list");
        ToolTipService.SetToolTip(ContextText, ContextText.Text);
    }

    private static string Many(int n, string word) => $"{n.ToString("N0", CultureInfo.CurrentCulture)} {word}{(n == 1 ? "" : "s")}";

    private void Root_Click(object sender, RoutedEventArgs e) => Click?.Invoke(this, e);
}
