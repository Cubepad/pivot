using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Stats;

namespace Pivot.App.Controls;

/// <summary>Fills a column heading button (StatSortHeaderStyle) of a table of a team's players.</summary>
public static class SortHeading
{
    public static void Fill(Button button, PlayerSort sort, string key, string label)
    {
        var sorted = sort.Key == key;
        button.Content = new TextBlock
        {
            Text = sort.Heading(key, label), FontSize = 12, TextWrapping = TextWrapping.NoWrap,
            FontWeight = sorted ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        };
        var name = key switch
        {
            "SCORE" => "performance score", "GP" => "games", "MIN" => "minutes", "PTS" => "points", "REB" => "rebounds", "AST" => "assists",
            "STL" => "steals", "BLK" => "blocks", "TOV" => "turnovers", "PF" => "fouls", "FG" => "field goals", "3PT" => "threes",
            "FT" => "free throws", "TS%" => "true shooting, which counts twos, threes and free throws", "FG%" => "field goal percentage", "3P%" => "three-point percentage", "PM" => "plus-minus", _ => label,
        };
        ToolTipService.SetToolTip(button, $"Sort by {name}");
        AutomationProperties.SetName(button, $"Sort by {name}" + (!sorted ? "" : sort.Descending ? ", sorted highest first" : ", sorted lowest first"));
    }
}
