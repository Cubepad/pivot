using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Pivot.App.Controls;

/// <summary>The scales that stand for Compare, as on the rail, in the colour of the text around them.</summary>
public sealed partial class CompareIcon : PathIcon
{
    /// <summary>On a 20 × 20 grid: the post on its foot, the beam, and two pans on their strings. To be stroked; only the pans have an inside to fill.</summary>
    internal const string Lines = "F1 M10,2.5 V17.5 M6,17.5 H14 M3.5,5 H16.5 M1.75,11.5 L4.5,5 M4.5,5 L7.25,11.5 M12.75,11.5 L15.5,5 M15.5,5 L18.25,11.5 " +
        "M1.75,11.5 H7.25 A2.75,2.75 0 0 1 1.75,11.5 Z M12.75,11.5 H18.25 A2.75,2.75 0 0 1 12.75,11.5 Z";

    // The same with every line as a shape of its own, as an icon is only ever filled.
    private const string Shapes = "F1 M9.35,2 H10.65 V17 H14 V18.3 H6 V17 H9.35 Z M3.2,4.35 H16.8 V5.65 H3.2 Z " +
        "M3.95,4.8 L5.05,4.8 L2.35,11.7 L1.25,11.7 Z M3.95,4.8 L5.05,4.8 L7.75,11.7 L6.65,11.7 Z M14.95,4.8 L16.05,4.8 L13.35,11.7 L12.25,11.7 Z M14.95,4.8 L16.05,4.8 L18.75,11.7 L17.65,11.7 Z " +
        "M1.1,11 H7.9 A3.4,3.4 0 0 1 1.1,11 Z M12.1,11 H18.9 A3.4,3.4 0 0 1 12.1,11 Z";

    public CompareIcon() => Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), Shapes);
}
