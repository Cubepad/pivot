using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Pivot.Core.Images;

namespace Pivot.App.Controls;

/// <summary>
/// Loads one cached image for one control. Shows the placeholder at once, finds the file off the UI thread, and applies
/// the result only if the control still wants the same key (rows get recycled). A file already on disk applies with no
/// fade; one that had to be downloaded asks for a fade. Failures leave the placeholder and delete nothing.
/// </summary>
internal sealed class ImageLoader(DispatcherQueue ui, Action showPlaceholder, Action<ImageSource, bool> apply)
{
    // Drawn somewhat larger than shown: covers the size step-up of wide windows, and scaling down a little stays smooth.
    private const double Oversample = 1.5;

    /// <summary>The display's pixels per layout unit, from the last control that was loaded.</summary>
    private static double s_displayScale = 1.25;

    /// <summary>Decoded sources by key and, for team logos, the pixel size they were drawn at (0 for photos): one drawing
    /// shared by every size would be rescaled with jagged edges. UI thread only: <see cref="ImageSource"/>s must not be created or touched elsewhere.</summary>
    private static readonly LruCache<(ImageKey Key, int Pixels), ImageSource> Memory = new(600);

    private ImageKey? _key;
    private int _pixels;
    private bool _applied;
    private int _version;
    private CancellationTokenSource? _cts;

    /// <summary>Start loading <paramref name="key"/>; null means "no image", so only the placeholder shows.</summary>
    /// <param name="size">The size it is shown at, in layout units; only team logos need it.</param>
    public void Load(ImageKey? key, double size = 0)
    {
        var pixels = key is { } wanted ? Pixels(wanted, size) : 0;
        if (key == _key && pixels == _pixels && (_applied || _cts is not null)) return;
        Cancel();
        _key = key;
        _pixels = pixels;
        _applied = false;
        if (key is { } hit && Memory.TryGet((hit, pixels), out var cached))
        {
            _applied = true;
            apply(cached, false); // already decoded: no placeholder, no fade
            return;
        }
        showPlaceholder();
        if (key is not { } k) return;

        var version = ++_version;
        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(k, version, cts));
    }

    /// <summary>Stop any load in flight (control unloaded). The key is kept so <see cref="Resume"/> can restart it.</summary>
    public void Cancel()
    {
        _version++;
        var cts = _cts;
        _cts = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Restart after an unload if the image never arrived.</summary>
    public void Resume()
    {
        var key = _key;
        if (key is null || _applied || _cts is not null) return; // _cts is only null after Cancel(): otherwise a load is already running
        var size = _pixels / (s_displayScale * Oversample);
        _key = null;
        Load(key, size);
    }

    /// <summary>Remembers the display's scale for the images decoded from now on.</summary>
    public static void SetDisplayScale(double scale)
    {
        if (scale > 0) s_displayScale = scale;
    }

    private static int Pixels(ImageKey key, double size) =>
        key.Kind == ImageKind.Team ? (int)Math.Ceiling(Math.Max(16, size) * s_displayScale * Oversample) : 0;

    private async Task RunAsync(ImageKey key, int version, CancellationTokenSource cts)
    {
        try
        {
            var ct = cts.Token;
            var cache = ((App)Application.Current).Services.GetRequiredService<ImageCache>();
            var fade = false;
            var path = cache.CachedPath(key);
            if (path is null)
            {
                fade = true;
                path = await cache.GetAsync(key, ct).ConfigureAwait(false);
            }
            if (path is null || ct.IsCancellationRequested) return;
            var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            ui.TryEnqueue(() => _ = ApplyAsync(key, version, bytes, fade));
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* placeholder stays */ }
    }

    private async Task ApplyAsync(ImageKey key, int version, byte[] bytes, bool fade)
    {
        try
        {
            if (version != _version || key != _key) return;
            var pixels = _pixels;
            var source = await DecodeAsync(key, bytes, pixels);
            if (source is null || version != _version || key != _key) return;
            Memory.Set((key, pixels), source);
            _applied = true;
            apply(source, fade);
        }
        catch (Exception) { /* corrupt or unreadable file: placeholder stays, nothing deleted */ }
    }

    /// <summary>Decodes image bytes into a source (SVG for teams, bitmap for players); null if the SVG fails to load. UI thread only.</summary>
    internal static async Task<ImageSource?> DecodeAsync(ImageKey key, byte[] bytes, int pixels)
    {
        using var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await ras.WriteAsync(bytes.AsBuffer());
        ras.Seek(0);
        if (key.Kind == ImageKind.Team)
        {
            var (width, height) = SvgSize.Fit(bytes, pixels);
            var svg = new SvgImageSource { RasterizePixelWidth = width, RasterizePixelHeight = height };
            var status = await svg.SetSourceAsync(ras);
            return status == SvgImageSourceLoadStatus.Success ? svg : null;
        }
        var bmp = new BitmapImage();
        await bmp.SetSourceAsync(ras);
        return bmp;
    }

    /// <summary>
    /// Decodes the file already on disk for <paramref name="key"/> into the memory cache; never downloads. The file is read
    /// off the UI thread, the decode and the cache write happen on it. Call from the UI thread.
    /// </summary>
    internal static async Task WarmAsync(ImageKey key, ImageCache cache, double size)
    {
        var pixels = Pixels(key, size);
        if (Memory.TryGet((key, pixels), out _)) return;
        var path = cache.CachedPath(key);
        if (path is null) return;
        var bytes = await Task.Run(() => File.ReadAllBytesAsync(path));
        if (Memory.TryGet((key, pixels), out _)) return; // a control loaded it meanwhile
        if (await DecodeAsync(key, bytes, pixels) is { } source) Memory.Set((key, pixels), source);
    }
}
