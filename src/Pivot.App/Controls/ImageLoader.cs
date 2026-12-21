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
    private ImageKey? _key;
    private bool _applied;
    private int _version;
    private CancellationTokenSource? _cts;

    /// <summary>Start loading <paramref name="key"/>; null means "no image", so only the placeholder shows.</summary>
    public void Load(ImageKey? key)
    {
        if (key == _key && (_applied || _cts is not null)) return;
        Cancel();
        _key = key;
        _applied = false;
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
        _key = null;
        Load(key);
    }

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
            ImageSource? source;
            using (var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream())
            {
                await ras.WriteAsync(bytes.AsBuffer());
                ras.Seek(0);
                if (key.Kind == ImageKind.Team)
                {
                    var svg = new SvgImageSource();
                    var status = await svg.SetSourceAsync(ras);
                    source = status == SvgImageSourceLoadStatus.Success ? svg : null;
                }
                else
                {
                    var bmp = new BitmapImage();
                    await bmp.SetSourceAsync(ras);
                    source = bmp;
                }
            }
            if (source is null || version != _version || key != _key) return;
            _applied = true;
            apply(source, fade);
        }
        catch (Exception) { /* corrupt or unreadable file: placeholder stays, nothing deleted */ }
    }
}
