using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Pivot.Core.Images;

namespace Pivot.App.Controls;

/// <summary>
/// Attached <c>Headshots.PlayerId</c> for <see cref="PersonPicture"/>: loads the player's cached headshot into
/// <c>ProfilePicture</c>. Initials show until it arrives, and stay if there is no headshot.
/// </summary>
public static class Headshots
{
    public static readonly DependencyProperty PlayerIdProperty = DependencyProperty.RegisterAttached(
        "PlayerId", typeof(int), typeof(Headshots), new PropertyMetadata(0, OnPlayerIdChanged));

    private static readonly ConditionalWeakTable<PersonPicture, ImageLoader> Loaders = new();
    private static readonly ConditionalWeakTable<PersonPicture, Storyboard> Fades = new();

    public static int GetPlayerId(PersonPicture picture) => (int)picture.GetValue(PlayerIdProperty);
    public static void SetPlayerId(PersonPicture picture, int value) => picture.SetValue(PlayerIdProperty, value);

    private static void OnPlayerIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PersonPicture picture) return;
        var id = (int)e.NewValue;
        var loader = Loaders.GetValue(picture, Create);
        loader.Load(id > 0 ? ImageKeys.Headshot(id) : null);
    }

    private static void StopFade(PersonPicture picture)
    {
        if (Fades.TryGetValue(picture, out var board)) { board.Stop(); Fades.Remove(picture); }
    }

    private static ImageLoader Create(PersonPicture picture)
    {
        var loader = new ImageLoader(
            picture.DispatcherQueue,
            () => { StopFade(picture); picture.ProfilePicture = null; picture.Opacity = 1; },
            (source, fade) =>
            {
                StopFade(picture);
                picture.ProfilePicture = (ImageSource)source;
                picture.Opacity = 1;
                if (!fade) return;
                var anim = new DoubleAnimation { From = 0.3, To = 1, Duration = TimeSpan.FromMilliseconds(150), FillBehavior = FillBehavior.Stop };
                Storyboard.SetTarget(anim, picture);
                Storyboard.SetTargetProperty(anim, "Opacity");
                var board = new Storyboard();
                board.Children.Add(anim);
                Fades.AddOrUpdate(picture, board);
                board.Begin();
            });
        picture.Loaded += (_, _) => loader.Resume();
        picture.Unloaded += (_, _) => loader.Cancel();
        return loader;
    }
}
