using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Pivot.App.Controls;

/// <summary>Shows a picture as it will be shared, and copies it or saves it as a PNG file.</summary>
internal static class ShareDialog
{
    private const double Sharpness = 2;

    private static bool _open; // a window can only show one dialog

    /// <param name="draw">Makes the picture, which has a <see cref="FrameworkElement.Width"/> of its own.</param>
    /// <param name="owner">An element of the window to show it in, whose theme the picture takes.</param>
    /// <param name="name">The file name to suggest, without its extension.</param>
    public static async Task ShowAsync(FrameworkElement owner, Func<FrameworkElement> draw, string name)
    {
        if (_open) return;
        _open = true;
        try
        {
            var picture = draw();
            // The one that is copied has twice the pixels, whatever the screen's scale is, so it is sharp on a phone too. Text is drawn for
            // the size it has on the page, so this is a second picture, at its full size and out of sight.
            var large = new Viewbox { Stretch = Stretch.UniformToFill, Width = Sharpness * picture.Width / owner.XamlRoot.RasterizationScale, Child = draw() };
            Canvas.SetLeft(large, -20000);
            var problem = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false, IsOpen = false };
            var dialog = new ContentDialog
            {
                RequestedTheme = owner.ActualTheme, // a dialog sits outside the window's own theme
                XamlRoot = owner.XamlRoot,
                Title = "Share as image",
                Content = new StackPanel
                {
                    Spacing = 12,
                    Children =
                    {
                        new Border { CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Center, Child =
                            new Viewbox { StretchDirection = StretchDirection.DownOnly, MaxWidth = picture.Width, MaxHeight = Math.Max(240, owner.XamlRoot.Size.Height - 260), Child = picture } },
                        new OutOfSight { Children = { large } },
                        problem,
                    },
                },
                PrimaryButtonText = "Copy",
                SecondaryButtonText = "Save\u2026",
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Primary,
            };
            dialog.Resources["ContentDialogMaxWidth"] = 960d;

            async void Do(ContentDialogButtonClickEventArgs args, Func<Task> work)
            {
                args.Cancel = true; // it stays open: the other button may be wanted too
                var wait = args.GetDeferral();
                try
                {
                    problem.IsOpen = false;
                    await work();
                }
                catch (Exception ex)
                {
                    App.Log(ex, "Sharing a picture failed");
                    (problem.Title, problem.Message, problem.IsOpen) = ("That didn't work", ex.Message, true);
                }
                finally { wait.Complete(); }
            }
            dialog.PrimaryButtonClick += (_, args) => Do(args, async () =>
            {
                await CopyAsync(large);
                (dialog.PrimaryButtonText, dialog.SecondaryButtonText) = ("Copied", "Save\u2026");
            });
            dialog.SecondaryButtonClick += (_, args) => Do(args, async () =>
            {
                if (await SaveAsync(large, name, owner)) (dialog.PrimaryButtonText, dialog.SecondaryButtonText) = ("Copy", "Saved");
            });
            await dialog.ShowAsync();
        }
        finally { _open = false; }
    }

    private static async Task CopyAsync(Viewbox picture)
    {
        var data = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        data.SetBitmap(RandomAccessStreamReference.CreateFromStream(await PngAsync(picture)));
        Clipboard.SetContent(data);
        Clipboard.Flush(); // still there once Pivot is closed
    }

    /// <summary>False when the file window was cancelled.</summary>
    private static async Task<bool> SaveAsync(Viewbox picture, string name, FrameworkElement owner)
    {
        var picker = new FileSavePicker(owner.XamlRoot.ContentIslandEnvironment.AppWindowId)
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary, SuggestedFileName = FileName(name), DefaultFileExtension = ".png",
        };
        picker.FileTypeChoices.Add("PNG image", [".png"]);
        if (await picker.PickSaveFileAsync() is not { Path.Length: > 0 } file) return false;
        using var png = await PngAsync(picture);
        await using var to = File.Create(file.Path);
        await png.AsStreamForRead().CopyToAsync(to);
        return true;
    }

    private static string FileName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));

    private static async Task<InMemoryRandomAccessStream> PngAsync(Viewbox picture)
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(picture);
        var pixels = (await bitmap.GetPixelsAsync()).ToArray();
        // The page rounds up to whole pixels of the screen, which leaves an edge outside the picture.
        var inside = (FrameworkElement)picture.Child;
        var width = Math.Min(bitmap.PixelWidth, (int)(Sharpness * inside.Width));
        var height = Math.Min(bitmap.PixelHeight, (int)(Sharpness * inside.ActualHeight));
        var whole = new byte[4 * width * height];
        for (var y = 0; y < height; y++) Array.Copy(pixels, 4 * y * bitmap.PixelWidth, whole, 4 * y * width, 4 * width);
        var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)width, (uint)height, 96, 96, whole);
        await encoder.FlushAsync();
        stream.Seek(0);
        return stream;
    }

    /// <summary>Takes no room, and a screen reader doesn't read what is in it.</summary>
    private sealed partial class OutOfSight : Canvas
    {
        public OutOfSight() => (Width, Height, IsHitTestVisible) = (0, 0, false);

        protected override AutomationPeer OnCreateAutomationPeer() => new Silent(this);

        private sealed partial class Silent(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override IList<AutomationPeer> GetChildrenCore() => [];
        }
    }
}
