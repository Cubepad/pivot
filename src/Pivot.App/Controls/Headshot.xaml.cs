using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Pivot.Core.Images;
using Pivot.Core.Players;

namespace Pivot.App.Controls;

/// <summary>
/// A player's headshot in a circle. The initials show until the photo arrives (and stay if there is none); once it
/// applies they are collapsed, so nothing shows through behind the photo.
/// </summary>
public sealed partial class Headshot : UserControl
{
    public static readonly DependencyProperty PlayerIdProperty = DependencyProperty.Register(
        nameof(PlayerId), typeof(int), typeof(Headshot), new PropertyMetadata(0, (d, _) => ((Headshot)d).Refresh()));

    public static readonly DependencyProperty DisplayNameProperty = DependencyProperty.Register(
        nameof(DisplayName), typeof(string), typeof(Headshot), new PropertyMetadata("", (d, _) => ((Headshot)d).UpdateInitials()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Headshot), new PropertyMetadata(32d, (d, _) => ((Headshot)d).ApplySize()));

    public static readonly DependencyProperty IsCutoutProperty = DependencyProperty.Register(
        nameof(IsCutout), typeof(bool), typeof(Headshot), new PropertyMetadata(false, (d, _) => ((Headshot)d).ApplySize()));

    private readonly ImageLoader _loader;
    private Storyboard? _fade;

    public Headshot()
    {
        InitializeComponent();
        _loader = new ImageLoader(DispatcherQueue, ShowPlaceholder, Show);
        Loaded += (_, _) => _loader.Resume();
        Unloaded += (_, _) => { if (!IsLoaded) _loader.Cancel(); }; // a recycled card can hear this after it is back on screen
        ApplySize();
    }

    public int PlayerId { get => (int)GetValue(PlayerIdProperty); set => SetValue(PlayerIdProperty, value); }
    public string DisplayName { get => (string)GetValue(DisplayNameProperty); set => SetValue(DisplayNameProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>No circle: the player stands on whatever is behind, for example a <see cref="TeamTile"/>.</summary>
    public bool IsCutout { get => (bool)GetValue(IsCutoutProperty); set => SetValue(IsCutoutProperty, value); }

    private void ApplySize()
    {
        Photo.RadiusX = Photo.RadiusY = IsCutout ? TeamTile.Corner : Size / 2;
        Circle.Visibility = IsCutout ? Visibility.Collapsed : Visibility.Visible;
        Root.Width = Root.Height = Size;
        InitialsText.FontSize = Math.Max(8, Size * 0.38);
    }

    private void UpdateInitials() => InitialsText.Text = Initials.From(DisplayName);

    private void Refresh() => _loader.Load(PlayerId > 0 ? ImageKeys.Headshot(PlayerId) : null);

    private void StopFade()
    {
        _fade?.Stop();
        _fade = null;
    }

    private void ShowPlaceholder()
    {
        StopFade();
        PhotoBrush.ImageSource = null;
        Photo.Opacity = 0;
        InitialsText.Visibility = Visibility.Visible;
    }

    private void Show(ImageSource source, bool fade)
    {
        StopFade();
        PhotoBrush.ImageSource = source;
        InitialsText.Visibility = Visibility.Collapsed;
        Photo.Opacity = 1;
        if (!fade) return;

        var anim = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(150), FillBehavior = FillBehavior.Stop };
        Storyboard.SetTarget(anim, Photo);
        Storyboard.SetTargetProperty(anim, "Opacity");
        var board = new Storyboard();
        board.Children.Add(anim);
        _fade = board;
        board.Begin();
    }
}
