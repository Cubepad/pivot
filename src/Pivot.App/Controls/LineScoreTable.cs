using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Games;

namespace Pivot.App.Controls;

/// <summary>One team's side of a <see cref="LineScoreTable"/>.</summary>
public sealed record LineScoreTeam(int TeamId, string Abbr, string Name, int? Pts);

/// <summary>Points per period and the total, a row per team, spread evenly over the full width.</summary>
public sealed partial class LineScoreTable : Grid
{
    public LineScoreTable()
    {
        RowSpacing = 6;
        AutomationProperties.SetName(this, "Points by quarter");
        for (var r = 0; r < 3; r++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
    }

    public void Show(LineScoreTeam away, LineScoreTeam home, string season, LineScore line)
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        var periods = line.PeriodLabels.Count;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 72 });
        for (var i = 0; i <= periods; i++) ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < periods; i++) Add(0, i + 1, line.PeriodLabels[i], "StatHeaderTextStyle");
        Add(0, periods + 1, "Total", "StatHeaderTextStyle");
        TeamRow(1, away, line.Away);
        TeamRow(2, home, line.Home);

        void TeamRow(int row, LineScoreTeam team, IReadOnlyList<int> points)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            label.Children.Add(new TeamLogo { TeamId = team.TeamId, Season = season, Abbreviation = team.Abbr, Size = 28, VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = team.Abbr, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            SetRow(label, row);
            Children.Add(label);
            for (var i = 0; i < periods; i++)
                Add(row, i + 1, i < points.Count ? points[i].ToString(CultureInfo.InvariantCulture) : "", "StatNumberTextStyle");
            Add(row, periods + 1, (team.Pts ?? points.Sum()).ToString(CultureInfo.InvariantCulture), "StatNumberTextStyle").FontWeight = FontWeights.Bold;
        }

        TextBlock Add(int row, int column, string text, string style)
        {
            var block = new TextBlock { Text = text, Style = (Style)Application.Current.Resources[style] };
            SetRow(block, row);
            SetColumn(block, column);
            Children.Add(block);
            return block;
        }
    }
}
