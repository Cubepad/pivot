using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Pivot.App.Controls;

/// <summary>
/// A team's last results as small W and L badges, oldest on the left, right-aligned. The record ("7-3") is the tooltip,
/// and stands in for the chips where they don't fit.
/// </summary>
public sealed partial class ResultChips : Panel
{
    private const double MaxChip = 22, MinChip = 17, Gap = 3;

    public static readonly DependencyProperty ResultsProperty = DependencyProperty.Register(nameof(Results),
        typeof(IReadOnlyList<bool>), typeof(ResultChips), new PropertyMetadata(null, (d, _) => ((ResultChips)d).Rebuild()));

    public static readonly DependencyProperty RecordProperty = DependencyProperty.Register(nameof(Record),
        typeof(string), typeof(ResultChips), new PropertyMetadata("", (d, _) => ((ResultChips)d).UpdateRecord()));

    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly List<bool> _shown = new(); // what the badges are painted for
    private ResultLook.Brushes? _won, _lost;
    private double _chip; // the chip size measure chose; 0 when they don't fit and the record shows

    /// <summary>True for a win, oldest first.</summary>
    public IReadOnlyList<bool>? Results { get => (IReadOnlyList<bool>?)GetValue(ResultsProperty); set => SetValue(ResultsProperty, value); }

    public string Record { get => (string)GetValue(RecordProperty); set => SetValue(RecordProperty, value); }

    public ResultChips()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent); // the gaps between chips show the tooltip too
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);
        Children.Add(_text);
        ActualThemeChanged += (_, _) => { _won = _lost = null; _shown.Clear(); Rebuild(); }; // the tints follow it
    }

    private void UpdateRecord()
    {
        _text.Text = Record;
        ToolTipService.SetToolTip(this, Record.Length > 0 ? $"Last 10: {Record}" : null);
        AutomationProperties.SetName(this, $"Last 10: {Record}");
    }

    private void Rebuild()
    {
        // Rows are recycled while scrolling: their badges stay, and only one whose result differs is painted again.
        var results = Results ?? [];
        while (Children.Count - 1 > results.Count) Children.RemoveAt(Children.Count - 1);
        while (Children.Count - 1 < results.Count) Children.Add(ResultLook.Badge());
        for (var i = 0; i < results.Count; i++)
        {
            var won = results[i];
            if (i < _shown.Count && _shown[i] == won) continue;
            var brushes = won ? _won ??= ResultLook.BrushesFor(true, ActualTheme) : _lost ??= ResultLook.BrushesFor(false, ActualTheme);
            ResultLook.Paint((Border)Children[i + 1], won ? "W" : "L", brushes); // the letter: colour is never the only signal
        }
        _shown.Clear();
        _shown.AddRange(results);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var chips = Children.Count - 1;
        var gaps = Math.Max(chips - 1, 0) * Gap;
        var room = chips == 0 ? 0 : Math.Min(MaxChip, Math.Floor((availableSize.Width - gaps) / chips));
        _chip = room >= MinChip ? room : 0;
        _text.Measure(availableSize);
        foreach (var c in Children.Skip(1)) c.Measure(new Size(_chip, _chip));
        return _chip > 0 ? new Size(chips * _chip + gaps, _chip) : _text.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Whichever isn't shown is arranged at no size, which clips it away without a second layout pass.
        _text.Arrange(_chip > 0 ? new Rect(0, 0, 0, 0)
            : new Rect(Math.Max(0, finalSize.Width - _text.DesiredSize.Width), 0, _text.DesiredSize.Width, finalSize.Height));
        var chips = Children.Count - 1;
        var x = finalSize.Width - (chips * _chip + Math.Max(chips - 1, 0) * Gap);
        for (var i = 1; i <= chips; i++, x += _chip + Gap)
            Children[i].Arrange(_chip > 0 ? new Rect(x, (finalSize.Height - _chip) / 2, _chip, _chip) : new Rect(0, 0, 0, 0));
        return finalSize;
    }
}
