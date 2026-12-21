namespace Pivot.Core.Layout;

/// <summary>How much larger pages are drawn in a wide window: text, logos and rows all step up together.</summary>
public static class ContentScale
{
    /// <summary>The page area's width, in effective pixels, from which pages step up one size.</summary>
    public const double WideWidth = 1600;
    public const double Wide = 1.15;

    public static double For(double width) => double.IsFinite(width) && width >= WideWidth ? Wide : 1;
}
