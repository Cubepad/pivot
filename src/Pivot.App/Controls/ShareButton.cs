using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>
/// A small button that shares something as a picture. With a <see cref="GameId"/> and <see cref="PlayerId"/> that is the player's line in the
/// game; elsewhere the page sets <see cref="Make"/>.
/// </summary>
public sealed partial class ShareButton : UserControl
{
    public static readonly DependencyProperty GameIdProperty = DependencyProperty.Register(nameof(GameId), typeof(string), typeof(ShareButton), new PropertyMetadata(""));
    public static readonly DependencyProperty PlayerIdProperty = DependencyProperty.Register(nameof(PlayerId), typeof(int), typeof(ShareButton), new PropertyMetadata(0));

    public ShareButton()
    {
        IsTabStop = false;
        var button = new Button
        {
            MinWidth = 28, Height = 28, Padding = new Thickness(6, 0, 6, 0), BorderThickness = new Thickness(0),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Content = new FontIcon { Glyph = "\uE72D", FontSize = 14, Style = CourtChart.Themed("FontIcon", "Foreground", "TextFillColorSecondaryBrush") },
        };
        ToolTipService.SetToolTip(button, "Share as image");
        AutomationProperties.SetName(button, "Share as image");
        button.Click += (_, _) => Share();
        Content = button;
    }

    public string GameId { get => (string)GetValue(GameIdProperty); set => SetValue(GameIdProperty, value ?? ""); }
    public int PlayerId { get => (int)GetValue(PlayerIdProperty); set => SetValue(PlayerIdProperty, value); }

    /// <summary>How to draw the picture, and a name for its file; null when there is nothing to share right now.</summary>
    public Func<(Func<FrameworkElement> Draw, string Name)?>? Make { get; set; }

    private void Share()
    {
        try
        {
            if (Make is null) ShareLine(this, GameId, PlayerId);
            else if (Make() is { } made) Show(this, made.Draw, made.Name);
        }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>Shares a player's line in a game.</summary>
    internal static void ShareLine(FrameworkElement owner, string gameId, int playerId)
    {
        try
        {
            using var db = ((App)Application.Current).Services.GetRequiredService<Func<PivotDb>>()();
            if (SavedViewModel.ReadPerformance(db, gameId, playerId) is not { } line) return;
            Show(owner, () => SharePicture.StatLine(line), $"{line.Name} {line.DateText}");
        }
        catch (Exception ex) { Fail(ex); }
    }

    private static async void Show(FrameworkElement owner, Func<FrameworkElement> draw, string name)
    {
        try { await ShareDialog.ShowAsync(owner, draw, name); }
        catch (Exception ex) { Fail(ex); }
    }

    private static void Fail(Exception ex)
    {
        App.Log(ex, "Making a picture to share failed");
        ((App)Application.Current).ShowError($"Couldn't make the picture: {ex.Message}");
    }
}
