using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pivot.Core.SeasonFeeds;

namespace Pivot.App.Controls;

/// <summary>The photos of a five-man group in a row; each opens its player.</summary>
public sealed partial class LineupFaces : UserControl
{
    public static readonly DependencyProperty PlayersProperty = DependencyProperty.Register(
        nameof(Players), typeof(IReadOnlyList<LineupPlayer>), typeof(LineupFaces), new PropertyMetadata(null, (d, _) => ((LineupFaces)d).Render()));

    private const double PhotoSize = 36, Gap = 6;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = Gap };

    public LineupFaces()
    {
        IsTabStop = false;
        Content = _row;
    }

    public IReadOnlyList<LineupPlayer>? Players { get => (IReadOnlyList<LineupPlayer>?)GetValue(PlayersProperty); set => SetValue(PlayersProperty, value); }

    /// <summary>In a narrow window the photos move together, and overlap when there is no other way.</summary>
    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
    {
        var count = Players?.Count ?? 0;
        _row.Spacing = count < 2 || double.IsInfinity(availableSize.Width) ? Gap : Math.Clamp((availableSize.Width - count * PhotoSize) / (count - 1), -PhotoSize / 2, Gap);
        return base.MeasureOverride(availableSize);
    }

    private void Render()
    {
        var players = Players ?? [];
        while (_row.Children.Count < players.Count)
        {
            var button = new Button
            {
                Padding = new Thickness(0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Content = new Headshot { Size = PhotoSize },
            };
            button.Click += (s, _) => ((App)Application.Current).Services.GetRequiredService<Navigator>().Go("Player", (int)((Button)s).Tag);
            _row.Children.Add(button);
        }
        for (var i = 0; i < _row.Children.Count; i++)
        {
            var button = (Button)_row.Children[i];
            button.Visibility = i < players.Count ? Visibility.Visible : Visibility.Collapsed;
            if (i >= players.Count) continue;
            var p = players[i];
            button.Tag = p.PlayerId;
            var photo = (Headshot)button.Content;
            (photo.DisplayName, photo.PlayerId) = (p.Name, p.PlayerId);
            ToolTipService.SetToolTip(button, p.Name);
            AutomationProperties.SetName(button, p.Name);
        }
    }
}
