using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.ViewModels;

namespace Pivot.App.Controls;

/// <summary>A saved comparison. The page decides what a click and the delete button do.</summary>
public sealed partial class ComparisonCard : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(SavedItem), typeof(ComparisonCard), new PropertyMetadata(null, (d, _) => ((ComparisonCard)d).Render()));

    public ComparisonCard() => InitializeComponent();

    public SavedItem? Item { get => (SavedItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    /// <summary>The button a "delete this?" flyout opens from.</summary>
    public FrameworkElement DeleteTarget => DeleteButton;

    public event RoutedEventHandler? Click;
    public event RoutedEventHandler? DeleteClick;

    private void Render()
    {
        if (Item is not { } item) return;
        var faces = item.Faces ?? [];
        NameText.Text = item.Name;
        DetailText.Text = Detail(item, faces);
        AutomationProperties.SetName(Root, $"{item}, open in Compare");
        AutomationProperties.SetName(DeleteButton, $"Delete {item.Name}");

        // The first player's colours on the left into the last one's on the right.
        if (faces.Count > 1 && faces[0].TeamId > 0 && faces[^1].TeamId > 0 && faces[0].TeamId != faces[^1].TeamId)
            Surface.SetGame(faces[^1].TeamId, faces[0].TeamId, faces[0].Season);
        else if (faces.Count > 0 && faces[0].TeamId > 0) Surface.SetTeam(faces[0].TeamId, faces[0].Season);
        else Surface.Clear();

        Faces.Children.Clear();
        Faces.ColumnDefinitions.Clear();
        for (var i = 0; i < faces.Count; i++)
        {
            Faces.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var face = Face(faces[i], faces.Count > 2 ? 52 : 64);
            Grid.SetColumn(face, i);
            Faces.Children.Add(face);
        }
    }

    private static string Detail(SavedItem item, IReadOnlyList<SavedFace> faces)
    {
        var seasons = faces.Select(f => f.Season).Where(s => s.Length > 0).Distinct().ToList();
        var mode = item.Mode switch
        {
            "HeadToHead" => "Head-to-head",
            "Career" => "Career",
            _ => seasons.Count == 1 ? seasons[0] : "Different seasons",
        };
        return $"{mode} \u00b7 saved {item.CreatedAt.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture)}";
    }

    private static StackPanel Face(SavedFace face, double size)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 2 };
        panel.Children.Add(new Headshot { Size = size, DisplayName = face.Name, PlayerId = face.PlayerId, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(Line(LastName(face.Name), 14, true, new Thickness(0, 6, 0, 0)));
        if (face.Pts is { } pts)
        {
            panel.Children.Add(Line(Number(pts), 24, true, default));
            var others = Line($"{Number(face.Reb)} REB \u00b7 {Number(face.Ast)} AST", 12, false, default);
            others.Style = (Style)Application.Current.Resources["StatHeaderTextStyle"];
            others.HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)panel.Children[^1]).Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = " PTS", FontSize = 12, FontWeight = FontWeights.Normal });
            panel.Children.Add(others);
        }
        return panel;
    }

    private static TextBlock Line(string text, double size, bool strong, Thickness margin)
    {
        var line = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Margin = margin,
            HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
        };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(line, FontNumeralAlignment.Tabular);
        return line;
    }

    private static string Number(double? value) => value?.ToString("0.0", CultureInfo.CurrentCulture) ?? "\u2014";

    private static string LastName(string name)
    {
        var space = name.IndexOf(' ');
        return space < 0 ? name : name[(space + 1)..];
    }

    private void Root_Click(object sender, RoutedEventArgs e) => Click?.Invoke(this, e);

    private void Delete_Click(object sender, RoutedEventArgs e) => DeleteClick?.Invoke(this, e);
}
