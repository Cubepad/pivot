using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Pivot.App.Controls;

/// <summary>The app's small movements. Every one is skipped when Windows' animation effects, or Pivot's own, are off.</summary>
internal static class Motion
{
    private static readonly Windows.UI.ViewManagement.UISettings Settings = new();

    /// <summary>The Animations switch on the Settings page.</summary>
    public static bool Allowed { get; set; } = true;

    public static bool WindowsAnimates => Settings.AnimationsEnabled;

    public static bool Enabled => Allowed && WindowsAnimates;

    /// <summary>Fades an element in while it slides from an offset into its place.</summary>
    public static void Enter(UIElement element, float dx = 0, float dy = 16, int delayMs = 0, int durationMs = 320)
    {
        if (!Enabled) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1));

        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, new Vector3(dx, dy, 0));
        slide.InsertKeyFrame(1, Vector3.Zero, ease);
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, ease);
        foreach (var a in new KeyFrameAnimation[] { slide, fade })
        {
            a.Duration = TimeSpan.FromMilliseconds(durationMs);
            a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }
        visual.StartAnimation("Translation", slide);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>A quick swell and settle, for a toggle that was just pressed.</summary>
    public static void Pop(FrameworkElement element)
    {
        if (!Enabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
        var pop = visual.Compositor.CreateSpringVector3Animation();
        pop.InitialValue = new Vector3(0.6f, 0.6f, 1);
        pop.FinalValue = Vector3.One;
        pop.DampingRatio = 0.45f;
        pop.Period = TimeSpan.FromMilliseconds(55);
        visual.StartAnimation("Scale", pop);
    }

    /// <summary>Turns an icon round and round.</summary>
    public static void Spin(FrameworkElement icon)
    {
        if (!Enabled) return;
        var visual = Centred(icon);
        var turn = visual.Compositor.CreateScalarKeyFrameAnimation();
        turn.InsertKeyFrame(0, 0);
        turn.InsertKeyFrame(1, 360, visual.Compositor.CreateLinearEasingFunction());
        turn.Duration = TimeSpan.FromMilliseconds(1000);
        turn.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation("RotationAngleInDegrees", turn);
    }

    /// <summary>Lets a spinning icon run on to upright and stop there.</summary>
    public static void Settle(FrameworkElement icon)
    {
        var visual = Centred(icon);
        if (!Enabled)
        {
            visual.StopAnimation("RotationAngleInDegrees");
            visual.RotationAngleInDegrees = 0;
            return;
        }
        var rest = visual.Compositor.CreateScalarKeyFrameAnimation(); // no first key frame: it starts from the current angle
        rest.InsertKeyFrame(1, 360, visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.6f), new Vector2(0.3f, 1)));
        rest.Duration = TimeSpan.FromMilliseconds(600);
        visual.StartAnimation("RotationAngleInDegrees", rest);
    }

    private static Visual Centred(FrameworkElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
        return visual;
    }
}
