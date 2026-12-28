using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pivot.App.Controls;

/// <summary>
/// One side's number in a comparison. The better one <see cref="Leads"/>: bold on a tint of its side's colour; the others are
/// quiet, unless nobody leads. <see cref="Note"/> says more ("9.9 of 16.5", "3rd"); a <see cref="Bar"/> (0 to 1) takes its place.
/// </summary>
public sealed record CompareSide(string Text, string AutomationName, Brush Brush, bool Leads = false, bool Even = false, string Note = "", double? Bar = null)
{
    public Visibility MarkVisibility => Leads ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoteVisibility => Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Windows.UI.Text.FontWeight Weight => Leads ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
}

/// <summary>A stat and everyone's number in it.</summary>
public sealed record CompareRowItem(string Label, IReadOnlyList<CompareSide> Sides);

/// <summary>Two players' or teams' numbers in one stat, facing each other.</summary>
public sealed partial class DuelRow : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(CompareRowItem), typeof(DuelRow),
        new PropertyMetadata(null, (d, _) => ((DuelRow)d).Render()));

    public DuelRow() => InitializeComponent();

    public CompareRowItem? Item { get => (CompareRowItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    private void Render()
    {
        if (Item is not { Sides.Count: 2 } item) return;
        LabelText.Text = item.Label;
        Show(item.Sides[0], LeftMark, LeftValue, LeftNote, LeftTrack, LeftBar, LeftLength, LeftRest);
        Show(item.Sides[1], RightMark, RightValue, RightNote, RightTrack, RightBar, RightLength, RightRest);
    }

    /// <summary>In a narrow window the numbers give room to the notes beside them.</summary>
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 420;
        LeftColumn.Width = RightColumn.Width = new GridLength(narrow ? 58 : 72);
        Root.ColumnSpacing = narrow ? 6 : 12;
    }

    private void Show(CompareSide side, Border mark, TextBlock value, TextBlock note, Grid track, Border bar, ColumnDefinition length, ColumnDefinition rest)
    {
        mark.Background = side.Brush;
        mark.Visibility = side.MarkVisibility;
        value.Text = side.Text;
        value.Style = (Style)Resources[side.Leads ? "LeadValueStyle" : side.Even ? "ValueStyle" : "QuietValueStyle"];
        AutomationProperties.SetName(value, side.AutomationName);
        note.Text = side.Note;
        track.Visibility = side.Bar is null ? Visibility.Collapsed : Visibility.Visible;
        if (side.Bar is not { } full) return;
        bar.Background = side.Brush;
        bar.Opacity = side.Leads || side.Even ? 1 : 0.45;
        length.Width = new GridLength(Math.Clamp(full, 0, 1), GridUnitType.Star);
        rest.Width = new GridLength(1 - Math.Clamp(full, 0, 1), GridUnitType.Star);
    }
}
