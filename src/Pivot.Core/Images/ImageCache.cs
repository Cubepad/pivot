using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Pivot.Core.Nba;

namespace Pivot.Core.Images;

/// <summary>
/// Disk cache for team logos and player headshots under <c>root\teams</c> and <c>root\players</c>.
/// Downloads run one at a time, at least <c>minInterval</c> apart; 429/5xx/timeouts retry after 2, 4 and 8 s
/// and are then given up for this instance. Images the CDN doesn't have leave a <c>.missing</c> marker for 30 days.
/// </summary>
public sealed class ImageCache(HttpMessageHandler handler, string root, TimeProvider? time = null, TimeSpan? minInterval = null)
{
    private static readonly TimeSpan MissingRetryAfter = TimeSpan.FromDays(30);
    private static readonly TimeSpan[] Backoff = { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8) };
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private const int SilhouettePlayerId = 0;

    private readonly HttpClient _http = new(handler);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TimeSpan _minInterval = minInterval ?? TimeSpan.FromMilliseconds(250);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<ImageKey, Lazy<Task<string?>>> _inFlight = new();
    private readonly ConcurrentDictionary<ImageKey, bool> _gaveUp = new();
    private long? _lastRequestStamp;
    private bool _silhouetteLoaded;
    private byte[]? _silhouetteHash;

    /// <summary>The cached file's path when it is on disk and valid; otherwise null. Disk only, never downloads.</summary>
    public string? CachedPath(ImageKey key)
    {
        var path = PathFor(key);
        if (!File.Exists(path)) return null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (!LooksValid(key.Kind, bytes))
            {
                File.Delete(path);
                return null;
            }
            if (key.Kind == ImageKind.Team) ConvertStyledLogo(path, bytes);
            return path;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>How many pictures are stored and how much room they take.</summary>
    public (int Count, long Bytes) Usage()
    {
        var (count, bytes) = (0, 0L);
        try
        {
            foreach (var file in Files())
            {
                if (file.Extension is not (".svg" or ".png")) continue;
                count++;
                bytes += file.Length;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* changing under us: what was counted so far */ }
        return (count, bytes);
    }

    /// <summary>
    /// Deletes every stored picture, and what is remembered about missing or failed ones. Waits for a running download, so
    /// none is cut off halfway. A file in use is left.
    /// </summary>
    public async Task ClearAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var file in Files().ToList()) TryDelete(file.FullName);
            _gaveUp.Clear();
        }
        finally { _gate.Release(); }
    }

    // Only the cache's own two folders and file types, whatever else may be under the root.
    private IEnumerable<FileInfo> Files() => new[] { "teams", "players" }
        .Select(folder => new DirectoryInfo(Path.Combine(root, folder))).Where(d => d.Exists)
        .SelectMany(d => d.EnumerateFiles()).Where(f => f.Extension is ".svg" or ".png" or ".missing" or ".tmp");

    /// <summary>Rewrites a logo cached before styles were inlined; any failure leaves the file as it was.</summary>
    private static void ConvertStyledLogo(string path, byte[] bytes)
    {
        var temp = path + ".tmp";
        try
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (!text.Contains("<style", StringComparison.OrdinalIgnoreCase)) return;
            var inlined = SvgStyleInliner.Inline(text);
            if (ReferenceEquals(inlined, text)) return;
            File.WriteAllBytes(temp, Encoding.UTF8.GetBytes(inlined));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
        }
    }

    /// <summary>The image's path, downloading it if needed; null when it is missing or the download failed.</summary>
    public async Task<string?> GetAsync(ImageKey key, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (CachedPath(key) is { } cached) return cached;
            if (IsMarkedMissing(key) || _gaveUp.ContainsKey(key)) return null;

            // Lazy with ExecutionAndPublication: the factory runs once per entry even when two callers race.
            var entry = _inFlight.GetOrAdd(key,
                k => new Lazy<Task<string?>>(() => DownloadAsync(k, ct), LazyThreadSafetyMode.ExecutionAndPublication));
            var task = entry.Value;
            try
            {
                return await task.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // The caller that started the shared download cancelled; ours is still wanted, so go again.
            }
            finally
            {
                // Removed here, not inside the task: a task that finishes synchronously would otherwise be added after its own removal.
                if (task.IsCompleted) _inFlight.TryRemove(new KeyValuePair<ImageKey, Lazy<Task<string?>>>(key, entry));
            }
        }
    }

    private async Task<string?> DownloadAsync(ImageKey key, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (CachedPath(key) is { } cached) return cached;
            if (IsMarkedMissing(key) || _gaveUp.ContainsKey(key)) return null;
            return await FetchAndStoreAsync(key, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<string?> FetchAndStoreAsync(ImageKey key, CancellationToken ct)
    {
        var (status, bytes) = await FetchWithRetryAsync(ImageKeys.UrlFor(key), ct).ConfigureAwait(false);
        if (status == FetchStatus.Failed) { _gaveUp[key] = true; return null; }
        if (status == FetchStatus.NotFound) { WriteMarker(key); return null; }

        if (key.Kind == ImageKind.Player)
        {
            // Unknown silhouette: saving could persist a generic silhouette for good, so give up this session instead.
            if (await IsSilhouetteAsync(bytes!, ct).ConfigureAwait(false) is not { } isSilhouette)
            {
                _gaveUp[key] = true;
                return null;
            }
            if (isSilhouette)
            {
                WriteMarker(key);
                return null;
            }
        }
        if (key.Kind == ImageKind.Team) bytes = Encoding.UTF8.GetBytes(SvgStyleInliner.Inline(Encoding.UTF8.GetString(bytes!)));
        if (!LooksValid(key.Kind, bytes!)) { _gaveUp[key] = true; return null; }

        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes!, ct).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            _gaveUp[key] = true;
            return null;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
        File.Delete(MarkerPath(key));
        return path;
    }

    /// <summary>True when the bytes match the CDN's generic silhouette; null when the silhouette couldn't be fetched (for the session).</summary>
    private async Task<bool?> IsSilhouetteAsync(byte[] bytes, CancellationToken ct)
    {
        if (!_silhouetteLoaded)
        {
            var (status, silhouette) = await FetchWithRetryAsync(
                ImageKeys.UrlFor(ImageKeys.Headshot(SilhouettePlayerId)), ct).ConfigureAwait(false);
            _silhouetteHash = status == FetchStatus.Ok ? SHA256.HashData(silhouette!) : null;
            _silhouetteLoaded = true;
        }
        return _silhouetteHash is null ? null : SHA256.HashData(bytes).AsSpan().SequenceEqual(_silhouetteHash);
    }

    private enum FetchStatus { Ok, NotFound, Failed }

    private async Task<(FetchStatus, byte[]?)> FetchWithRetryAsync(Uri url, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            await PaceAsync(ct).ConfigureAwait(false);
            var retryable = false;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", NbaStatsClient.UserAgent);
                // ResponseHeadersRead would leave the body read without a time limit; the files are small, so buffer under HttpClient.Timeout.
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) return (FetchStatus.NotFound, null);
                if (response.IsSuccessStatusCode)
                    return (FetchStatus.Ok, await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
                retryable = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
                if (!retryable) return (FetchStatus.Failed, null);
            }
            catch (HttpRequestException) { retryable = true; }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { retryable = true; }  // HttpClient timeout

            if (!retryable || attempt >= Backoff.Length) return (FetchStatus.Failed, null);
            await Task.Delay(Backoff[attempt], _time, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Waits until at least the minimum interval has passed since the previous request began.</summary>
    private async Task PaceAsync(CancellationToken ct)
    {
        if (_lastRequestStamp is { } last)
        {
            var remaining = _minInterval - _time.GetElapsedTime(last);
            if (remaining > TimeSpan.Zero) await Task.Delay(remaining, _time, ct).ConfigureAwait(false);
        }
        _lastRequestStamp = _time.GetTimestamp();
    }

    private bool IsMarkedMissing(ImageKey key)
    {
        var marker = MarkerPath(key);
        if (!File.Exists(marker)) return false;
        try
        {
            if (DateTimeOffset.TryParse(File.ReadAllText(marker), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var written)
                && _time.GetUtcNow() - written < MissingRetryAfter)
                return true;
            File.Delete(marker);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    private void WriteMarker(ImageKey key)
    {
        try
        {
            var marker = MarkerPath(key);
            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            File.WriteAllText(marker, _time.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture), Encoding.UTF8);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool LooksValid(ImageKind kind, byte[] bytes) => kind == ImageKind.Team
        ? Encoding.UTF8.GetString(bytes).Contains("<svg", StringComparison.OrdinalIgnoreCase)
        : bytes.AsSpan().StartsWith(PngSignature);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string PathFor(ImageKey key) => Path.Combine(root, FolderFor(key), key.Id + (key.Kind == ImageKind.Team ? ".svg" : ".png"));

    private string MarkerPath(ImageKey key) => Path.Combine(root, FolderFor(key), key.Id + ".missing");

    private static string FolderFor(ImageKey key) => key.Kind == ImageKind.Team ? "teams" : "players";
}
