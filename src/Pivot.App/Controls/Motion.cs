using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;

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

    /// <summary>Fades an element in where it stands.</summary>
    public static void Fade(UIElement element, int durationMs)
    {
        if (!Enabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, visual.Compositor.CreateLinearEasingFunction());
        fade.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Keeps a list that just opened out of sight until <see cref="Unroll"/> brings it in. A popup says it has opened only
    /// after a frame or more, in which the whole list would show and then start again from nothing.</summary>
    public static void HideUntilUnrolled(UIElement element)
    {
        if (!Enabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity");
        visual.Opacity = 0;
    }

    /// <summary>Slides an element from an offset into its place, without fading.</summary>
    public static void Slide(UIElement element, float dx, int durationMs = 280)
    {
        if (!Enabled) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var slide = visual.Compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, new Vector3(dx, 0, 0));
        slide.InsertKeyFrame(1, Vector3.Zero, visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1)));
        slide.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation("Translation", slide);
    }

    /// <summary>A list unrolling downwards from the control above it, as Windows' own menus do: it slides out from under its top edge.</summary>
    public static void Unroll(FrameworkElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (Enabled) element.UpdateLayout();
        var hidden = (float)element.ActualHeight / 2;
        if (!Enabled || hidden <= 0)
        {
            visual.Opacity = 1; // it may have been hidden as it opened
            return;
        }
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var compositor = visual.Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0, 0), new Vector2(0, 1));
        var time = TimeSpan.FromMilliseconds(250);

        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, new Vector3(0, -hidden, 0));
        slide.InsertKeyFrame(1, Vector3.Zero, ease);
        slide.Duration = time;
        // What is still above the top edge stays out of sight; the clip goes once it has nothing left to hide.
        var clip = compositor.CreateInsetClip(0, hidden, 0, 0);
        var uncover = compositor.CreateScalarKeyFrameAnimation();
        uncover.InsertKeyFrame(0, hidden);
        uncover.InsertKeyFrame(1, 0, ease);
        uncover.Duration = time;
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, compositor.CreateLinearEasingFunction());
        fade.Duration = TimeSpan.FromMilliseconds(83);

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        visual.Clip = clip;
        visual.StartAnimation("Translation", slide);
        clip.StartAnimation("TopInset", uncover);
        visual.StartAnimation("Opacity", fade);
        batch.Completed += (_, _) => { if (ReferenceEquals(visual.Clip, clip)) visual.Clip = null; };
        batch.End();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, Action> Glowing = new();

    /// <summary>Gives an element another opacity for a moment: quickly there, held, slowly back. Without animations it changes at once and
    /// changes back, since it says something. Another one before the first is over takes its place.</summary>
    /// <param name="rest">The element's own opacity.</param>
    /// <param name="back">When it starts going back and when it is there, in milliseconds. All within 3150, so that things that change
    /// together end together.</param>
    /// <param name="delayMs">Waits this long first; all the times count from then.</param>
    public static void Glow(UIElement element, double peak, double rest = 0, (int From, int To)? back = null, int delayMs = 0)
    {
        if (Glowing.TryGetValue(element, out var stop)) stop();
        if (!Enabled)
        {
            element.Opacity = peak;
            var off = element.DispatcherQueue.CreateTimer();
            (off.Interval, off.IsRepeating) = (TimeSpan.FromSeconds(3), false);
            off.Tick += (_, _) => element.Opacity = rest;
            off.Start();
            Glowing.AddOrUpdate(element, off.Stop);
            return;
        }
        var (from, to) = back ?? (2150, 3150);
        var glow = new DoubleAnimationUsingKeyFrames();
        glow.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(150), Value = peak });
        glow.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(from), Value = peak });
        glow.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(to), Value = rest });
        Storyboard.SetTarget(glow, element);
        Storyboard.SetTargetProperty(glow, "Opacity");
        var story = new Storyboard { Children = { glow }, BeginTime = TimeSpan.FromMilliseconds(delayMs) };
        Glowing.AddOrUpdate(element, story.Stop);
        story.Begin();
    }

    /// <summary>Ends a <see cref="Glow"/> at once.</summary>
    public static void EndGlow(UIElement element, double rest)
    {
        if (Glowing.TryGetValue(element, out var stop)) stop();
        element.Opacity = rest;
    }

    /// <summary>Slides an element up into its place, without fading.</summary>
    public static void Rise(UIElement element, int delayMs = 0)
    {
        if (!Enabled) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var slide = visual.Compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, new Vector3(0, 12, 0));
        slide.InsertKeyFrame(1, Vector3.Zero, visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1)));
        slide.Duration = TimeSpan.FromMilliseconds(300);
        slide.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        slide.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        visual.StartAnimation("Translation", slide);
    }

    /// <summary>A text takes another's place from below, while the one before leaves upwards. <paramref name="before"/> is collapsed
    /// but for that moment.</summary>
    public static void Replace(UIElement before, UIElement now)
    {
        if (!Enabled) return;
        before.Visibility = Visibility.Visible;
        ElementCompositionPreview.SetIsTranslationEnabled(before, true);
        var visual = ElementCompositionPreview.GetElementVisual(before);
        var compositor = visual.Compositor;
        var time = TimeSpan.FromMilliseconds(220);
        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, Vector3.Zero);
        slide.InsertKeyFrame(1, new Vector3(0, -14, 0), compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0), new Vector2(1, 0.5f)));
        slide.Duration = time;
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 1);
        fade.InsertKeyFrame(1, 0, compositor.CreateLinearEasingFunction());
        fade.Duration = time;
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        visual.StartAnimation("Translation", slide);
        visual.StartAnimation("Opacity", fade);
        batch.Completed += (_, _) => before.Visibility = Visibility.Collapsed;
        batch.End();
        Enter(now, dy: 16, delayMs: 80, durationMs: 300);
    }

    /// <summary>A number takes another's place as on a scoreboard's wheel: both move up together, so that they never cover each other,
    /// however big they are. <paramref name="before"/> is collapsed but for that moment.</summary>
    /// <param name="by">How far they move: at least the height of the digits.</param>
    public static void Roll(UIElement before, UIElement now, float by)
    {
        if (!Enabled) return;
        before.Visibility = Visibility.Visible;
        var compositor = ElementCompositionPreview.GetElementVisual(now).Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.3f, 0.6f), new Vector2(0.2f, 1));
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        Move(before, 0, -by, 1, 0);
        Move(now, by, 0, 0, 1);
        batch.Completed += (_, _) => before.Visibility = Visibility.Collapsed;
        batch.End();

        void Move(UIElement element, float from, float to, float seen, float then)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var slide = compositor.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(0, new Vector3(0, from, 0));
            slide.InsertKeyFrame(1, new Vector3(0, to, 0), ease);
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, seen);
            fade.InsertKeyFrame(1, then, ease);
            slide.Duration = fade.Duration = TimeSpan.FromMilliseconds(450);
            visual.StartAnimation("Translation", slide);
            visual.StartAnimation("Opacity", fade);
        }
    }

    /// <summary>A score badge coming in: it fades in while its number rises into place.</summary>
    /// <param name="done">Runs when it is there. Not for a page that left before that: its animations end too.</param>
    public static void Settle(UIElement box, UIElement number, int delayMs, Action done)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(box).Compositor;
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        Enter(box, dy: 0, delayMs: delayMs, durationMs: 380);
        Enter(number, dy: 10, delayMs: delayMs + 60, durationMs: 420);
        batch.Completed += (_, _) => done();
        batch.End();
    }

    /// <summary>Ends an <see cref="Enter"/> at once, with the element in its place.</summary>
    public static void EndEnter(UIElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Translation");
        visual.StopAnimation("Opacity");
        visual.Opacity = 1;
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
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
}
