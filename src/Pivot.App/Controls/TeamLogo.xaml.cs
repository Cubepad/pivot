using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Pivot.Core.Images;

namespace Pivot.App.Controls;

/// <summary>
/// A team's logo from the image cache, or a rounded abbreviation badge until it loads, when it fails, and for
/// seasons that have no logo (Seattle before 2008-09).
/// </summary>
public sealed partial class TeamLogo : UserControl
{
    public static readonly DependencyProperty TeamIdProperty = Register(nameof(TeamId), typeof(int), 0);
    public static readonly DependencyProperty SeasonProperty = Register(nameof(Season), typeof(string), "");
    public static readonly DependencyProperty AbbreviationProperty = Register(nameof(Abbreviation), typeof(string), "");
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(TeamLogo),
        new PropertyMetadata(24d, (d, _) => ((TeamLogo)d).ApplySize()));

    private static DependencyProperty Register(string name, Type type, object fallback) =>
        DependencyProperty.Register(name, type, typeof(TeamLogo),
            new PropertyMetadata(fallback, (d, _) => ((TeamLogo)d).Refresh()));

    private readonly ImageLoader _loader;
    private Storyboard? _fade;

    public TeamLogo()
    {
        InitializeComponent();
        _loader = new ImageLoader(DispatcherQueue, ShowPlaceholder, Show);
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateBadgeBrush);
        Loaded += (_, _) =>
        {
            ImageLoader.SetDisplayScale(XamlRoot?.RasterizationScale ?? 0);
            UpdateBadgeBrush();
            _loader.Resume();
        };
        Unloaded += (_, _) => { if (!IsLoaded) _loader.Cancel(); }; // a recycled card can hear this after it is back on screen
        ApplySize();
    }

    public int TeamId { get => (int)GetValue(TeamIdProperty); set => SetValue(TeamIdProperty, value); }
    public string Season { get => (string)GetValue(SeasonProperty); set => SetValue(SeasonProperty, value); }
    public string Abbreviation { get => (string)GetValue(AbbreviationProperty); set => SetValue(AbbreviationProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    private void ApplySize()
    {
        Root.Width = Root.Height = Size;
        Badge.CornerRadius = new CornerRadius(Math.Max(2, Size / 6));
        if (TeamId > 0) Refresh(); // each size has its own drawing
    }

    private void Refresh()
    {
        BadgeText.Text = Abbreviation ?? "";
        AutomationProperties.SetName(this, Abbreviation ?? "");
        UpdateBadgeBrush();
        // Wait for a usable season (properties arrive one at a time); the badge shows meanwhile.
        _loader.Load(TeamId > 0 && Season is { Length: >= 4 } ? ImageKeys.Logo(TeamId, Season) : null, Size);
    }

    private void UpdateBadgeBrush()
    {
        var brush = TeamBrushes.Visible(TeamId, Season ?? "", ActualTheme);
        BadgeText.Foreground = brush;
        Badge.BorderBrush = brush;
    }

    private void ShowPlaceholder()
    {
        _fade?.Stop();
        _fade = null;
        Logo.Source = null;
        Logo.Opacity = 0;
        Badge.Visibility = Visibility.Visible;
    }

    private void Show(ImageSource source, bool fade)
    {
        Logo.Source = source;
        Badge.Visibility = Visibility.Collapsed;
        _fade?.Stop();
        _fade = null;
        Logo.Opacity = 1;
        if (!fade) return;

        var anim = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(150), FillBehavior = FillBehavior.Stop };
        Storyboard.SetTarget(anim, Logo);
        Storyboard.SetTargetProperty(anim, "Opacity");
        var board = new Storyboard();
        board.Children.Add(anim);
        _fade = board;
        board.Begin();
    }
}
