using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;
using WinRT;

namespace Pivot.App;

/// <summary>
/// The colour of the buttons, links and windows. Windows' own unless the user picks another in Settings. Team colours, scores and
/// charts keep theirs.
/// </summary>
public static class Accent
{
    /// <summary>The seven shades WinUI makes its accent brushes from. Buttons use Light2 in the dark theme and Dark1 in the light one.</summary>
    private static readonly string[] Keys = ["SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3", "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3"];

    /// <summary>Those seven for each colour. Words on a button have at least 5.5 to 1 against it in both themes, and links more.</summary>
    private static readonly Dictionary<string, Color[]> Palette = new()
    {
        ["Pivot"] = Shades("7B3FE4 A06BFA BE98FF DCC6FF 6A31CC 5524B0 35107E"), // the logo's: its tile from top to bottom, rim and shadow (tools/icon.svg)
        ["Blue"] = Shades("0078D4 0091F8 4CC2FF 99EBFF 0067C0 003E92 001A68"),
        ["Pink"] = Shades("C8447F E06A9F F79CC4 FFC9DF B0336C 862350 5E1437"),
        ["Teal"] = Shades("0E8A8F 2FAEB3 62D0D4 A8EAEC 0B7378 08555A 053A3D"),
        ["Green"] = Shades("4F8A22 74B043 A3D977 CDEFB0 417519 2F5711 1F3C0A"),
        ["Graphite"] = Shades("6B7280 8E96A5 C3CAD6 DDE2EA 4F5663 3B414C 282D35"),
    };

    /// <summary>A colour as it is shown in Settings. Any name that isn't in the palette is Windows' own.</summary>
    public static Color Of(string name) => Palette.TryGetValue(name, out var p) ? p[0] : new UISettings().GetColorValue(UIColorType.Accent);

    private static Color[] Shades(string all) => [.. all.Split(' ').Select(h => Color.FromArgb(255, Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..], 16)))];

    /// <summary>Puts a colour's shades in place of Windows' ones. Enough for what isn't made yet; <see cref="Repaint"/> does the rest.</summary>
    public static void Use(string name)
    {
        var all = Application.Current.Resources;
        for (var i = 0; i < Keys.Length; i++)
            if (Palette.TryGetValue(name, out var p)) all[Keys[i]] = p[i]; else all.Remove(Keys[i]);
    }

    /// <summary>
    /// WinUI's accent brushes, with the shade each has in the dark theme and in the light one. Every control shares them, and once
    /// made they don't look their colour up again, so a colour picked while the app runs is put on them.
    /// </summary>
    private static readonly (string Key, int Dark, int Light)[] Brushes =
    [
        ("AccentFillColorDefaultBrush", 2, 4), ("AccentFillColorSecondaryBrush", 2, 4), ("AccentFillColorTertiaryBrush", 2, 4),
        ("AccentFillColorSelectedTextBackgroundBrush", 0, 0), ("SystemFillColorAttentionBrush", 2, 0),
        ("AccentTextFillColorPrimaryBrush", 3, 5), ("AccentTextFillColorSecondaryBrush", 3, 6), ("AccentTextFillColorTertiaryBrush", 2, 4),
        ("TextControlElevationBorderFocusedBrush", 2, 4), ("SystemControlHighlightAccentBrush", 0, 0), ("SystemControlForegroundAccentBrush", 0, 0),
        ("SystemControlHyperlinkTextBrush", 0, 0), ("SystemControlBackgroundAccentBrush", 0, 0),
    ];

    /// <summary>
    /// The greys that windows, dialogs, menus, lists and the content lie on. Each keeps its lightness and only takes on the colour,
    /// so everything stands out from what is under it as much as it does without one.
    /// </summary>
    private static readonly HashSet<string> Surfaces =
    [
        "LayerFillColorDefaultBrush", // the content, over the window's Mica
        "SolidBackgroundFillColorBaseBrush", "SolidBackgroundFillColorSecondaryBrush", "SolidBackgroundFillColorTertiaryBrush", // dialogs, tips
        "SolidBackgroundFillColorQuarternaryBrush", "SolidBackgroundFillColorQuinaryBrush", "SolidBackgroundFillColorSenaryBrush",
        "AcrylicInAppFillColorDefaultBrush", "AcrylicBackgroundFillColorDefaultBrush", "AcrylicInAppFillColorBaseBrush", "AcrylicBackgroundFillColorBaseBrush", // drop-downs, flyouts, tooltips
        "ControlFillColorInputActiveBrush", // calendars, and a box being typed in
        Menu,
    ];
    /// <summary>Menus are see-through, over a blur that takes no colour, so theirs goes on this.</summary>
    private const string Menu = "DesktopAcrylicTransparentBrush";

    /// <summary>What WinUI's blurred brushes were before they were given a colour.</summary>
    private static readonly Dictionary<(bool Dark, string Key), (Color Tint, Color Fallback, double Opacity)> Blurs = [];
    private static Color[]? _shown; // the picked colour's shades, or null for Windows' own
    private static bool _changed, _dark;

    /// <summary>Raised when brushes have been given other colours, for whatever copied a colour out of one.</summary>
    public static event Action? Repainted;

    /// <summary>
    /// Colours the brushes of the theme the window shows. Those of the other wait until it is shown, or WinUI could make them with
    /// this one's colours. Nothing is touched while the colour is, and has been, Windows' own.
    /// </summary>
    public static void Repaint(string name, bool dark, ResourceDictionary? popout = null)
    {
        var picked = Palette.GetValueOrDefault(name);
        if (picked is null && !_changed || new AccessibilitySettings().HighContrast) return;
        (_shown, _changed, _dark) = (picked, true, dark);
        var p = picked ?? Windows();
        foreach (var (key, inDark, inLight) in Brushes)
            foreach (var made in Made(Application.Current.Resources, key))
                if (made is SolidColorBrush brush) brush.Color = p[dark ? inDark : inLight];
                else if (made is LinearGradientBrush { GradientStops: [var line, var rest, ..] }) // the line under a box being typed in, and its other sides
                    (line.Color, rest.Color) = (p[dark ? inDark : inLight], Plain("ControlStrokeColorDefaultBrush") ?? rest.Color);
        foreach (var key in Surfaces)
            foreach (var made in Made(Application.Current.Resources, key)) Cover(key, made);
        if (popout is not null)
            foreach (var made in Made(popout, Popout)) Cover("own " + Popout, made);
        Repainted?.Invoke();
    }

    /// <summary>The search box's list has a brush of its own in MainWindow.xaml, which isn't among the app's.</summary>
    private const string Popout = "AutoSuggestBoxSuggestionsListBackground";

    private static Color[] Windows()
    {
        var windows = new UISettings();
        return [.. new[] { UIColorType.Accent, UIColorType.AccentLight1, UIColorType.AccentLight2, UIColorType.AccentLight3, UIColorType.AccentDark1, UIColorType.AccentDark2, UIColorType.AccentDark3 }.Select(windows.GetColorValue)];
    }

    private static void Cover(string key, object made)
    {
        if (made is SolidColorBrush plain)
        {
            // Not read from the brush: WinUI makes its light brushes with dark colours when asked for them while Windows is dark.
            if (key == Menu) plain.Color = _shown is null ? Color.FromArgb(0, 0, 0, 0) : Toned(_dark ? Color.FromArgb(0x99, 0x2C, 0x2C, 0x2C) : Color.FromArgb(0x99, 0xF6, 0xF6, 0xF6));
            else if (Plain(key) is { } own) plain.Color = Toned(own);
        }
        else if (made is AcrylicBrush blur)
        {
            // These have no plain colour, but theirs are written in the brush itself, so it is right about them.
            var own = Blurs.TryGetValue((_dark, key), out var o) ? o : Blurs[(_dark, key)] = (blur.TintColor, blur.FallbackColor, blur.TintOpacity);
            (blur.TintColor, blur.FallbackColor) = (Toned(own.Tint), Toned(own.Fallback));
            blur.TintOpacity = _shown is null ? own.Opacity : 0.6; // WinUI's own is too thin for a colour to show
        }
    }

    /// <summary>The brushes with a name in WinUI's lists and the app's, for the theme the window shows.</summary>
    private static IEnumerable<object> Made(ResourceDictionary d, string key)
    {
        foreach (var theme in _dark ? new[] { "Default", "Dark" } : new[] { "Light" })
            if (d.ThemeDictionaries.TryGetValue(theme, out var t) && t is ResourceDictionary r && r.TryGetValue(key, out var made)) yield return made;
        foreach (var m in d.MergedDictionaries)
            foreach (var made in Made(m, key)) yield return made;
    }

    /// <summary>
    /// The plain colour WinUI makes a brush from, in the theme shown, or null if it has none. Merged lists come first: a list without
    /// a name can answer with what WinUI has built in, for the theme Windows is in rather than the app.
    /// </summary>
    private static Color? Plain(string key)
    {
        return Find(Application.Current.Resources, key[..^"Brush".Length]) is Color color ? color : null;

        static object? Find(ResourceDictionary d, string name)
        {
            foreach (var m in d.MergedDictionaries.Reverse())
                if (Find(m, name) is { } found) return found;
            foreach (var theme in _dark ? new[] { "Default", "Dark" } : new[] { "Light" })
                if (d.ThemeDictionaries.TryGetValue(theme, out var t) && t is ResourceDictionary r && r.TryGetValue(name, out var v)) return v;
            return null;
        }
    }

    /// <summary>What the window is tinted with around the content. Null for Windows' own. The greys are the ones Mica has of itself.</summary>
    public static Color? Frame(bool dark) => _shown is null ? null : Toned(dark ? Color.FromArgb(255, 0x20, 0x20, 0x20) : Color.FromArgb(255, 0xF3, 0xF3, 0xF3));

    /// <summary>
    /// A grey with the picked colour's hue, as light as it was. Worked out in OKLab, where the same L looks equally light in every hue;
    /// simply mixing the colour in makes a dark grey lighter and a light one darker, and the steps between surfaces go.
    /// </summary>
    private static Color Toned(Color grey)
    {
        if (_shown is not { } p) return grey;
        var (light, _, _) = Lab(grey);
        var (_, a, b) = Lab(p[0]);
        var strength = Math.Sqrt(a * a + b * b);
        // Near white there is little room for colour, and none at white. A colour that is nearly grey, like Graphite, gives less.
        var much = (light > 0.6 ? Math.Min(0.02, 0.39 * (1 - light)) : 0.026 + 0.034 * light) * Math.Min(1, strength / 0.06);
        return Rgb(light, a / strength * much, b / strength * much, grey.A);
    }

    private static (double L, double A, double B) Lab(Color c)
    {
        static double Linear(byte v) => v / 255.0 is var x && x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        var (r, g, b) = (Linear(c.R), Linear(c.G), Linear(c.B));
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    private static Color Rgb(double light, double a, double b, byte alpha)
    {
        static byte Byte(double x) => (byte)Math.Round(255 * Math.Clamp(x <= 0.0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055, 0, 1));
        var l = Math.Pow(light + 0.3963377774 * a + 0.2158037573 * b, 3);
        var m = Math.Pow(light - 0.1055613458 * a - 0.0638541728 * b, 3);
        var s = Math.Pow(light - 0.0894841775 * a - 1.2914855480 * b, 3);
        return Color.FromArgb(alpha, Byte(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s), Byte(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s), Byte(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s));
    }
}

/// <summary>
/// The window's Mica, with the picked colour over it. One for as long as the window is open: a MicaBackdrop that has been replaced
/// still hears of the theme changing, and fails with "The parameter is incorrect".
/// </summary>
public sealed partial class WindowMica : IDisposable
{
    private readonly MicaController _mica = new();
    private readonly SystemBackdropConfiguration _set = new() { IsInputActive = true };

    /// <summary>For a window that has no SystemBackdrop. Where there is no Mica it gets a MicaBackdrop, which is a plain colour then, and null is returned.</summary>
    public static WindowMica? For(Window window)
    {
        if (MicaController.IsSupported()) return new(window);
        window.SystemBackdrop = new MicaBackdrop();
        return null;
    }

    private WindowMica(Window window)
    {
        _mica.SetSystemBackdropConfiguration(_set);
        _mica.AddSystemBackdropTarget(window.As<ICompositionSupportsSystemBackdrop>());
        window.Activated += (_, e) => _set.IsInputActive = e.WindowActivationState != WindowActivationState.Deactivated; // plain while another window is in front
    }

    /// <summary>Takes the picked colour's tint for the theme the window shows, or none for Windows' own.</summary>
    public void Show(bool dark)
    {
        (_set.Theme, _set.IsHighContrast) = (dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light, new AccessibilitySettings().HighContrast);
        if (_set.IsHighContrast || Accent.Frame(dark) is not { } tint) { _mica.ResetProperties(); return; }
        (_mica.TintColor, _mica.FallbackColor) = (tint, tint); // the second is for when it is plain
        (_mica.TintOpacity, _mica.LuminosityOpacity) = (0.92f, 1);
    }

    public void Dispose() => _mica.Dispose();
}
