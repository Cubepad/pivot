using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace Pivot.App.Controls;

/// <summary>
/// A team's last results as small W and L chips, oldest on the left, right-aligned. The record ("7-3") is the tooltip,
/// and stands in for the chips where they don't fit.
/// </summary>
public sealed partial class ResultChips : Panel
{
    private const double ChipSize = 20, Gap = 3;

    // White on these passes 4.5:1 in both themes, and the letters mean the colour is never the only signal.
    private static readonly Color Won = Color.FromArgb(255, 0x10, 0x7C, 0x10), Lost = Color.FromArgb(255, 0xC4, 0x2B, 0x1C);

    public static readonly DependencyProperty ResultsProperty = DependencyProperty.Register(nameof(Results),
        typeof(IReadOnlyList<bool>), typeof(ResultChips), new PropertyMetadata(null, (d, _) => ((ResultChips)d).Rebuild()));

    public static readonly DependencyProperty RecordProperty = DependencyProperty.Register(nameof(Record),
        typeof(string), typeof(ResultChips), new PropertyMetadata("", (d, _) => ((ResultChips)d).UpdateRecord()));

    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };
    private bool _chipsFit;

    /// <summary>True for a win, oldest first.</summary>
    public IReadOnlyList<bool>? Results { get => (IReadOnlyList<bool>?)GetValue(ResultsProperty); set => SetValue(ResultsProperty, value); }

    public string Record { get => (string)GetValue(RecordProperty); set => SetValue(RecordProperty, value); }

    public ResultChips()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent); // the gaps between chips show the tooltip too
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);
        Children.Add(_text);
    }

    private void UpdateRecord()
    {
        _text.Text = Record;
        ToolTipService.SetToolTip(this, Record.Length > 0 ? $"Last 10: {Record}" : null);
        AutomationProperties.SetName(this, $"Last 10: {Record}");
    }

    private void Rebuild()
    {
        while (Children.Count > 1) Children.RemoveAt(1);
        foreach (var won in Results ?? [])
            Children.Add(new Border
            {
                Width = ChipSize, Height = ChipSize, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(won ? Won : Lost),
                Child = new TextBlock
                {
                    Text = won ? "W" : "L", FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            });
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var chips = Children.Count - 1;
        var chipsWidth = chips * ChipSize + Math.Max(chips - 1, 0) * Gap;
        _chipsFit = chips > 0 && chipsWidth <= availableSize.Width;
        foreach (var c in Children) c.Measure(availableSize);
        return _chipsFit ? new Size(chipsWidth, ChipSize) : _text.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Whichever isn't shown is arranged at no size, which clips it away without a second layout pass.
        _text.Arrange(_chipsFit ? new Rect(0, 0, 0, 0)
            : new Rect(Math.Max(0, finalSize.Width - _text.DesiredSize.Width), 0, _text.DesiredSize.Width, finalSize.Height));
        var chips = Children.Count - 1;
        var x = finalSize.Width - (chips * ChipSize + Math.Max(chips - 1, 0) * Gap);
        for (var i = 1; i <= chips; i++, x += ChipSize + Gap)
            Children[i].Arrange(_chipsFit ? new Rect(x, (finalSize.Height - ChipSize) / 2, ChipSize, ChipSize) : new Rect(0, 0, 0, 0));
        return finalSize;
    }
}
