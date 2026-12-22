using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Pivot.App.Controls;

/// <summary>The rail's destinations; each has an outline and a filled look, and its own selection animation.</summary>
public enum RailIconKind { Home, Games, Standings, Playoffs, Teams, Players, Compare, Saved, Settings }

/// <summary>
/// Content for one rail item: an outline icon over a label. <see cref="SetSelected"/> fills the icon, hides the label
/// and plays the icon's own short animation, like the Microsoft Store's rail.
/// </summary>
public sealed partial class RailIcon : UserControl
{
    // Segoe Fluent Icons has outline and solid forms of these.
    private static readonly Dictionary<RailIconKind, (string Outline, string Filled)> Glyphs = new()
    {
        [RailIconKind.Home] = ("\uE80F", "\uEA8A"),
        [RailIconKind.Games] = ("\uE787", "\uEA89"),
        [RailIconKind.Players] = ("\uE77B", "\uEA8C"),
        [RailIconKind.Saved] = ("\uE734", "\uE735"),
        [RailIconKind.Settings] = ("\uE713", "\uF8B0"),
    };

    // The font has no solid forms for these, so they are drawn as closed shapes on a 20 × 20 grid: stroked when idle,
    // filled when selected. F1 is nonzero fill; Compare keeps the default even-odd so the circles' overlap stays open.
    private static readonly Dictionary<RailIconKind, string> Shapes = new()
    {
        // A podium.
        [RailIconKind.Standings] = "F1 M2.5,10.5 H7 V17.5 H2.5 Z M7.75,5.5 H12.25 V17.5 H7.75 Z M13,8.5 H17.5 V17.5 H13 Z",
        // A trophy: the cup, its two handles, the stem and the base.
        [RailIconKind.Playoffs] =
            "F1 M6,2.5 H14 V8 C14,10.5 12.2,12.25 10,12.25 C7.8,12.25 6,10.5 6,8 Z " +
            "M6,4 H2.75 V5.5 C2.75,7.6 4.1,8.9 6.1,9 V7.4 C5,7.3 4.4,6.6 4.4,5.6 H6 Z " +
            "M14,4 H17.25 V5.5 C17.25,7.6 15.9,8.9 13.9,9 V7.4 C15,7.3 15.6,6.6 15.6,5.6 H14 Z " +
            "M9,12.25 H11 V15 H9 Z M6.25,15 H13.75 V17.5 H6.25 Z",
        // Two people, the second behind the first.
        [RailIconKind.Teams] =
            "F1 M10.25,6.5 A2.75,2.75 0 1 1 4.75,6.5 A2.75,2.75 0 1 1 10.25,6.5 Z " +
            "M2.5,17.5 C2.5,13.6 4.7,11.5 7.5,11.5 C10.3,11.5 12.5,13.6 12.5,17.5 Z " +
            "M16.25,7.5 A2.25,2.25 0 1 1 11.75,7.5 A2.25,2.25 0 1 1 16.25,7.5 Z " +
            "M13.6,17.5 H17.5 C17.5,14.3 16,12.5 14,12.5 C13.2,12.5 12.6,12.75 12.1,13.2 C13,14.3 13.6,15.7 13.6,17.5 Z",
        // Two overlapping circles.
        [RailIconKind.Compare] =
            "M12.5,10 A5,5 0 1 1 2.5,10 A5,5 0 1 1 12.5,10 Z M17.5,10 A5,5 0 1 1 7.5,10 A5,5 0 1 1 17.5,10 Z",
    };

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(RailIconKind), typeof(RailIcon),
        new PropertyMetadata(RailIconKind.Home, (d, _) => ((RailIcon)d).ApplyKind()));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(RailIcon),
        new PropertyMetadata("", (d, e) => ((RailIcon)d).LabelBlock.Text = (string)e.NewValue ?? ""));

    private bool _selected;
    private Storyboard? _pop;

    public RailIcon()
    {
        InitializeComponent();
        ApplyKind();
    }

    public RailIconKind Kind
    {
        get => (RailIconKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Shows the item as selected or not; <paramref name="animate"/> is false for the first, silent update.</summary>
    public void SetSelected(bool selected, bool animate)
    {
        var changed = selected != _selected;
        _selected = selected;
        if (Glyphs.TryGetValue(Kind, out var pair)) Glyph.Glyph = selected ? pair.Filled : pair.Outline;
        VisualStateManager.GoToState(this, selected ? "Selected" : "Unselected", animate);
        if (selected && changed && animate && Motion.Enabled) PlayPop();
    }

    private void ApplyKind()
    {
        if (Glyph is null) return; // before InitializeComponent
        if (Glyphs.TryGetValue(Kind, out var pair))
        {
            Glyph.Glyph = _selected ? pair.Filled : pair.Outline;
            Glyph.Visibility = Visibility.Visible;
            Shape.Visibility = Visibility.Collapsed;
        }
        else
        {
            Shape.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), Shapes[Kind]);
            Shape.Visibility = Visibility.Visible;
            Glyph.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Each destination's own little flourish, about a third of a second.</summary>
    private void PlayPop()
    {
        _pop?.Stop();
        Pop.CenterX = 10;
        Pop.CenterY = Kind == RailIconKind.Standings ? 17.5 : 10; // the podium grows up from its base (y 17.5)
        var sb = new Storyboard();
        switch (Kind)
        {
            case RailIconKind.Home: // a hop
                Add(sb, "TranslateY", (0, 0), (0.12, -4), (0.26, 0), (0.34, -1), (0.4, 0));
                break;
            case RailIconKind.Games: // a page flip
                Add(sb, "ScaleX", (0, 1), (0.12, 0.1), (0.26, 1.05), (0.34, 1));
                break;
            case RailIconKind.Standings: // the bars rise
                Add(sb, "ScaleY", (0, 0.4), (0.24, 1.08), (0.34, 1));
                break;
            case RailIconKind.Playoffs: // the trophy is lifted
                Add(sb, "TranslateY", (0, 0), (0.14, -4), (0.3, 0.5), (0.38, 0));
                Add(sb, "ScaleX", (0, 1), (0.14, 1.12), (0.34, 1));
                Add(sb, "ScaleY", (0, 1), (0.14, 1.12), (0.34, 1));
                break;
            case RailIconKind.Teams: // a pop
                Add(sb, "ScaleX", (0, 1), (0.14, 1.2), (0.3, 1));
                Add(sb, "ScaleY", (0, 1), (0.14, 1.2), (0.3, 1));
                break;
            case RailIconKind.Compare: // the circles squeeze together and spring apart
                Add(sb, "ScaleX", (0, 1), (0.14, 0.7), (0.28, 1.1), (0.36, 1));
                break;
            case RailIconKind.Saved: // the star wobbles and pops
                Add(sb, "Rotation", (0, 0), (0.14, 18), (0.28, -6), (0.36, 0));
                Add(sb, "ScaleX", (0, 1), (0.16, 1.2), (0.36, 1));
                Add(sb, "ScaleY", (0, 1), (0.16, 1.2), (0.36, 1));
                break;
            case RailIconKind.Settings: // the gear turns once round, so it stops exactly where it rests
                Add(sb, "Rotation", (0, 0), (0.7, 360));
                break;
        }
        _pop = sb;
        sb.Begin();
    }

    private void Add(Storyboard sb, string property, params (double Seconds, double Value)[] frames)
    {
        var anim = new DoubleAnimationUsingKeyFrames();
        foreach (var (seconds, value) in frames)
        {
            anim.KeyFrames.Add(new EasingDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromSeconds(seconds),
                Value = value,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        }
        anim.FillBehavior = FillBehavior.Stop; // leave the transform at rest afterwards
        Storyboard.SetTarget(anim, Pop);
        Storyboard.SetTargetProperty(anim, property);
        sb.Children.Add(anim);
    }
}
