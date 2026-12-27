using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Pivot.App.Controls;

/// <summary>A small button that shows a game's score in a window of its own, which stays when Pivot is closed.</summary>
public sealed partial class ScoreButton : UserControl
{
    private const string Tip = "Show the score in a small window";

    public ScoreButton()
    {
        IsTabStop = false;
        var button = new Button
        {
            MinWidth = 28, Height = 28, Padding = new Thickness(6, 0, 6, 0), BorderThickness = new Thickness(0),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Content = new FontIcon { Glyph = "\uE8A7", FontSize = 14, Style = CourtChart.Themed("FontIcon", "Foreground", "TextFillColorSecondaryBrush") },
        };
        ToolTipService.SetToolTip(button, Tip);
        AutomationProperties.SetName(button, Tip);
        button.Click += (_, _) => Open();
        Content = button;
    }

    public string GameId { get; set; } = "";

    private void Open()
    {
        if (GameId.Length == 0 || XamlRoot is not { ContentIslandEnvironment.AppWindowId: var id }) return;
        var app = (App)Application.Current;
        try { app.Services.GetRequiredService<MiniPlayers>().OpenScore(GameId, AppWindow.GetFromWindowId(id)); }
        catch (Exception ex)
        {
            App.Log(ex, "Opening the score popup failed");
            app.ShowError($"Couldn't open the small window: {ex.Message}");
        }
    }
}
