using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Time.Testing;
using Pivot.Core.Images;

namespace Pivot.Core.Tests;

public sealed class ImageCacheTests : IDisposable
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
    private static readonly byte[] OtherPng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9 };
    private static readonly byte[] Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pivot-images-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    /// <summary>Answers by URL from a script; records each request with the fake time it began.</summary>
    private sealed class Cdn(FakeTimeProvider time) : HttpMessageHandler
    {
        public ConcurrentQueue<(Uri Url, DateTimeOffset At)> Requests { get; } = new();
        public Func<Uri, int, Task<HttpResponseMessage>> Respond { get; set; } = (_, _) => throw new InvalidOperationException("no script");

        public int CountFor(Uri url) => Requests.Count(r => r.Url == url);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Enqueue((request.RequestUri!, time.GetUtcNow()));
            return Respond(request.RequestUri!, CountFor(request.RequestUri!));
        }
    }

    private static Task<HttpResponseMessage> Reply(HttpStatusCode status, byte[]? body = null) =>
        Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body ?? []) });

    private (ImageCache Cache, Cdn Cdn) Rig(Func<Uri, int, Task<HttpResponseMessage>> respond)
    {
        var cdn = new Cdn(_time) { Respond = respond };
        return (new ImageCache(cdn, _root, _time), cdn);
    }

    /// <summary>Awaits the task while stepping the fake clock so pacing and backoff delays elapse.</summary>
    private async Task<T> Run<T>(Task<T> task)
    {
        for (var i = 0; i < 2000 && !task.IsCompleted; i++)
        {
            await Task.Delay(1);
            _time.Advance(TimeSpan.FromMilliseconds(100));
        }
        return await task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("")]
    [InlineData("200")]
    [InlineData("abcd-ef")]
    public void Logo_for_seattle_with_unusable_season_is_null_not_a_throw(string season)
    {
        Assert.Null(ImageKeys.Logo(1610612760, season));
        Assert.NotNull(ImageKeys.Logo(1610612738, season));
    }

    [Fact]
    public void Logo_url_and_seattle_exception()
    {
        var logo = ImageKeys.Logo(1610612738, "2025-26");
        Assert.Equal(new Uri("https://cdn.nba.com/logos/nba/1610612738/primary/L/logo.svg"), ImageKeys.UrlFor(logo!.Value));
        Assert.Null(ImageKeys.Logo(1610612760, "2007-08"));
        Assert.Equal(new Uri("https://cdn.nba.com/logos/nba/1610612760/primary/L/logo.svg"),
            ImageKeys.UrlFor(ImageKeys.Logo(1610612760, "2008-09")!.Value));
        Assert.Equal(new Uri("https://cdn.nba.com/headshots/nba/latest/260x190/2544.png"),
            ImageKeys.UrlFor(ImageKeys.Headshot(2544)));
    }

    [Fact]
    public async Task Downloads_once_and_reuses_the_file()
    {
        var (cache, cdn) = Rig((_, _) => Reply(HttpStatusCode.OK, Svg));
        var key = new ImageKey(ImageKind.Team, 1610612738);
        Assert.Null(cache.CachedPath(key));

        var first = await Run(cache.GetAsync(key, default));
        var second = await Run(cache.GetAsync(key, default));

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Equal(first, cache.CachedPath(key));
        Assert.Equal(Path.Combine(_root, "teams", "1610612738.svg"), first);
        Assert.Single(cdn.Requests);
        Assert.Equal(Svg, await File.ReadAllBytesAsync(first!));
    }

    private static readonly byte[] StyledSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\"><style>.st0{fill:#008348;}</style><path class=\"st0\" d=\"M0 0\"/></svg>"u8.ToArray();

    [Fact]
    public async Task Downloaded_team_logo_is_saved_inlined()
    {
        var (cache, _) = Rig((_, _) => Reply(HttpStatusCode.OK, StyledSvg));

        var path = await Run(cache.GetAsync(new ImageKey(ImageKind.Team, 1610612738), default));

        var text = await File.ReadAllTextAsync(path!);
        Assert.DoesNotContain("<style", text);
        Assert.Contains("fill=\"#008348\"", text);
    }

    [Fact]
    public void Cached_styled_logo_is_converted_on_read()
    {
        var dir = Path.Combine(_root, "teams");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "1610612738.svg");
        File.WriteAllBytes(file, StyledSvg);
        var cache = new ImageCache(new Cdn(_time), _root, _time);

        var path = cache.CachedPath(new ImageKey(ImageKind.Team, 1610612738));

        Assert.Equal(file, path);
        var text = File.ReadAllText(file);
        Assert.DoesNotContain("<style", text);
        Assert.Contains("fill=\"#008348\"", text);
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public async Task Sends_the_stats_client_user_agent()
    {
        string? agent = null;
        var cdn = new Cdn(_time);
        cdn.Respond = (_, _) => Reply(HttpStatusCode.OK, Svg);
        var cache = new ImageCache(new Probe(cdn, r => agent = r.Headers.UserAgent.ToString()), _root, _time);
        await Run(cache.GetAsync(new ImageKey(ImageKind.Team, 1), default));
        Assert.Contains("Chrome/145", agent);
    }

    private sealed class Probe(HttpMessageHandler inner, Action<HttpRequestMessage> look) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            look(request);
            return base.SendAsync(request, ct);
        }
    }

    [Fact]
    public async Task Concurrent_requests_share_one_download()
    {
        // A 404 leaves nothing on disk for a second download to find, so only the in-flight sharing can make this one request.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (cache, cdn) = Rig(async (_, _) => { await release.Task; return new HttpResponseMessage(HttpStatusCode.NotFound); });
        var key = new ImageKey(ImageKind.Team, 5);

        var a = cache.GetAsync(key, default);
        var b = cache.GetAsync(key, default);
        await Task.Delay(50);
        release.SetResult();
        var both = await Run(Task.WhenAll(a, b));

        Assert.Null(both[0]);
        Assert.Null(both[1]);
        Assert.Single(cdn.Requests);
    }

    [Fact]
    public async Task Waiter_still_gets_the_image_when_the_first_caller_cancels()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (cache, cdn) = Rig(async (_, n) =>
        {
            if (n == 1) await release.Task;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Svg) };
        });
        var key = new ImageKey(ImageKind.Team, 6);
        using var cts = new CancellationTokenSource();

        var first = cache.GetAsync(key, cts.Token);
        await Task.Delay(50);
        var second = cache.GetAsync(key, default);
        await Task.Delay(50);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        release.SetResult();

        Assert.NotNull(await Run(second));
    }

    [Fact]
    public async Task Downloads_are_paced()
    {
        var (cache, cdn) = Rig((_, _) => Reply(HttpStatusCode.OK, Svg));
        var keys = new[] { 1, 2, 3 }.Select(i => new ImageKey(ImageKind.Team, i)).ToArray();

        var paths = await Run(Task.WhenAll(keys.Select(k => cache.GetAsync(k, default))));

        Assert.All(paths, Assert.NotNull);
        var starts = cdn.Requests.Select(r => r.At).Order().ToArray();
        Assert.Equal(3, starts.Length);
        Assert.True(starts[1] - starts[0] >= TimeSpan.FromMilliseconds(250));
        Assert.True(starts[2] - starts[1] >= TimeSpan.FromMilliseconds(250));
    }

    private static Task<HttpResponseMessage> SilhouetteCdn(Uri url) =>
        Reply(HttpStatusCode.OK, url.AbsolutePath.EndsWith("/0.png") || url.AbsolutePath.EndsWith("/7.png") ? OtherPng : Png);

    [Fact]
    public async Task Silhouette_counts_as_missing()
    {
        var (cache, cdn) = Rig((url, _) => SilhouetteCdn(url));
        var key = ImageKeys.Headshot(7);

        Assert.Null(await Run(cache.GetAsync(key, default)));
        var marker = Path.Combine(_root, "players", "7.missing");
        Assert.True(File.Exists(marker));
        Assert.False(File.Exists(Path.Combine(_root, "players", "7.png")));

        var before = cdn.Requests.Count;
        _time.Advance(TimeSpan.FromDays(29));
        Assert.Null(await Run(cache.GetAsync(key, default)));
        Assert.Equal(before, cdn.Requests.Count);

        _time.Advance(TimeSpan.FromDays(2));
        Assert.Null(await Run(cache.GetAsync(key, default)));
        Assert.Equal(before + 1, cdn.Requests.Count);
        Assert.Equal(2, cdn.CountFor(ImageKeys.UrlFor(key)));
    }

    [Fact]
    public async Task A_different_headshot_is_saved_and_the_silhouette_is_fetched_once()
    {
        var (cache, cdn) = Rig((url, _) => SilhouetteCdn(url));

        var a = await Run(cache.GetAsync(ImageKeys.Headshot(2544), default));
        var b = await Run(cache.GetAsync(ImageKeys.Headshot(201939), default));

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(1, cdn.CountFor(ImageKeys.UrlFor(ImageKeys.Headshot(0))));
        Assert.False(File.Exists(Path.Combine(_root, "players", "0.png")));
    }

    [Fact]
    public async Task Silhouette_fetch_failure_saves_nothing_for_the_session()
    {
        var (cache, cdn) = Rig((url, _) => url.AbsolutePath.EndsWith("/0.png")
            ? Reply(HttpStatusCode.Forbidden) : Reply(HttpStatusCode.OK, OtherPng));

        Assert.Null(await Run(cache.GetAsync(ImageKeys.Headshot(7), default)));
        Assert.False(File.Exists(Path.Combine(_root, "players", "7.png")));
        Assert.False(File.Exists(Path.Combine(_root, "players", "7.missing")));
        Assert.Null(await Run(cache.GetAsync(ImageKeys.Headshot(8), default)));
        Assert.Equal(1, cdn.CountFor(ImageKeys.UrlFor(ImageKeys.Headshot(0))));
        Assert.False(Directory.Exists(Path.Combine(_root, "players")));
    }

    [Fact]
    public async Task Not_found_counts_as_missing()
    {
        var (cache, cdn) = Rig((_, _) => Reply(HttpStatusCode.NotFound));
        var key = new ImageKey(ImageKind.Team, 99);

        Assert.Null(await Run(cache.GetAsync(key, default)));
        Assert.True(File.Exists(Path.Combine(_root, "teams", "99.missing")));
        Assert.Null(await Run(cache.GetAsync(key, default)));
        Assert.Single(cdn.Requests);

        _time.Advance(TimeSpan.FromDays(31));
        Assert.Null(await Run(cache.GetAsync(key, default)));
        Assert.Equal(2, cdn.Requests.Count);
    }

    [Fact]
    public async Task Server_errors_retry_then_give_up_for_the_session()
    {
        var (cache, cdn) = Rig((_, n) => n <= 3 ? Reply(HttpStatusCode.ServiceUnavailable) : Reply(HttpStatusCode.OK, Svg));
        Assert.NotNull(await Run(cache.GetAsync(new ImageKey(ImageKind.Team, 1), default)));
        Assert.Equal(4, cdn.Requests.Count);

        var (failing, failCdn) = Rig((_, _) => Reply(HttpStatusCode.ServiceUnavailable));
        var key = new ImageKey(ImageKind.Team, 2);
        Assert.Null(await Run(failing.GetAsync(key, default)));
        Assert.Equal(4, failCdn.Requests.Count);
        Assert.False(File.Exists(Path.Combine(_root, "teams", "2.missing")));

        Assert.Null(await Run(failing.GetAsync(key, default)));
        Assert.Equal(4, failCdn.Requests.Count);
    }

    [Fact]
    public async Task Retries_back_off_two_four_and_eight_seconds()
    {
        var (cache, cdn) = Rig((_, _) => Reply(HttpStatusCode.TooManyRequests));
        var task = cache.GetAsync(new ImageKey(ImageKind.Team, 3), default);
        Assert.Null(await Run(task));
        var at = cdn.Requests.Select(r => r.At).ToArray();
        Assert.Equal(4, at.Length);
        Assert.True(at[1] - at[0] >= TimeSpan.FromSeconds(2));
        Assert.True(at[2] - at[1] >= TimeSpan.FromSeconds(4));
        Assert.True(at[3] - at[2] >= TimeSpan.FromSeconds(8));
    }

    [Fact]
    public void Corrupt_cached_file_is_deleted()
    {
        var (cache, _) = Rig((_, _) => Reply(HttpStatusCode.OK, Png));
        Directory.CreateDirectory(Path.Combine(_root, "players"));
        var path = Path.Combine(_root, "players", "5.png");
        File.WriteAllBytes(path, [1, 2, 3, 4, 5, 6, 7, 8, 9]);

        Assert.Null(cache.CachedPath(ImageKeys.Headshot(5)));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Write_is_atomic()
    {
        var (cache, _) = Rig((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new HangingContent() }));
        using var cts = new CancellationTokenSource();
        var key = new ImageKey(ImageKind.Team, 8);

        var task = cache.GetAsync(key, cts.Token);
        await Task.Delay(50);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);

        Assert.False(File.Exists(Path.Combine(_root, "teams", "8.svg")));
        Assert.Null(cache.CachedPath(key));
    }

    /// <summary>A body that starts, then waits until the read is cancelled.</summary>
    private sealed class HangingContent : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            await Task.Delay(Timeout.Infinite);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct) =>
            Task.Delay(Timeout.Infinite, ct);

        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }
}
