using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace Pivot.Core.Nba;

/// <summary>How hard to try one request.</summary>
/// <param name="MaxAttempts">Attempts in all, including the first (at most 4: the backoff has three steps).</param>
/// <param name="Timeout">Per-attempt wait, on top of the HttpClient's own timeout; null leaves only the HttpClient's.</param>
public sealed record RequestOptions(int MaxAttempts = 4, TimeSpan? Timeout = null)
{
    /// <summary>Sync: retries 429/5xx/timeouts with backoff.</summary>
    public static readonly RequestOptions Default = new();

    /// <summary>A page waiting on the answer: one try, 10 s at most, so offline shows quickly.</summary>
    public static readonly RequestOptions OnDemand = new(1, TimeSpan.FromSeconds(10));
}

public interface INbaStatsClient
{
    Task<IReadOnlyList<StatsTable>> GetAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct,
        RequestOptions? options = null);

    /// <summary>Same request pipeline as <see cref="GetAsync"/>, but returns the cloned JSON root (v3 endpoints have no resultSets).</summary>
    Task<JsonElement> GetJsonAsync(string endpoint, IReadOnlyDictionary<string, string> parameters, CancellationToken ct,
        RequestOptions? options = null);
}

/// <summary>
/// Client for https://stats.nba.com/stats/{endpoint}. Serialises calls, paces them to at least
/// <c>minInterval</c> apart, and retries 429/5xx/timeouts with 2s, 4s, 8s backoff
/// (fewer, or none, when <see cref="RequestOptions.MaxAttempts"/> says so).
/// The request timeout (30 s) is configured on the supplied HttpClient; <see cref="RequestOptions.Timeout"/> can shorten it.
/// </summary>
public sealed class NbaStatsClient : INbaStatsClient
{
    private const string BaseUrl = "https://stats.nba.com/stats/";

    /// <summary>Browser-like User-Agent shared with the image downloads.</summary>
    internal const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/145.0.0.0 Safari/537.36";
    private static readonly TimeSpan[] Backoff = { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8) };

    private readonly HttpClient _http;
    private readonly TimeSpan _minInterval;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long? _lastAttemptStamp;

    public NbaStatsClient(HttpClient http, TimeSpan minInterval,
        Func<TimeSpan, CancellationToken, Task>? delay = null, TimeProvider? time = null)
    {
        _http = http;
        _minInterval = minInterval;
        _delay = delay ?? Task.Delay;
        _time = time ?? TimeProvider.System;
    }

    public async Task<IReadOnlyList<StatsTable>> GetAsync(string endpoint,
        IReadOnlyDictionary<string, string> parameters, CancellationToken ct, RequestOptions? options = null)
        => Parse(endpoint, "application/json", await SendAsync(endpoint, parameters, options ?? RequestOptions.Default, ct).ConfigureAwait(false));

    public async Task<JsonElement> GetJsonAsync(string endpoint,
        IReadOnlyDictionary<string, string> parameters, CancellationToken ct, RequestOptions? options = null)
    {
        var body = await SendAsync(endpoint, parameters, options ?? RequestOptions.Default, ct).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new NbaApiException($"{endpoint} returned invalid JSON", null, ex);
        }
    }

    // The one send loop: gate, pacing, headers, retries. Returns the body of a successful JSON response.
    private async Task<string> SendAsync(string endpoint,
        IReadOnlyDictionary<string, string> parameters, RequestOptions options, CancellationToken ct)
    {
        var url = BuildUrl(endpoint, parameters);
        var retries = Math.Clamp(options.MaxAttempts - 1, 0, Backoff.Length);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                await WaitForPacingAsync(ct).ConfigureAwait(false);
                _lastAttemptStamp = _time.GetTimestamp();

                NbaApiException failure;
                // The per-attempt wait, if any, cancels this token; the caller's own cancellation still wins below.
                using var attemptCts = options.Timeout is null ? null : CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (options.Timeout is { } limit) attemptCts!.CancelAfter(limit);
                var token = attemptCts?.Token ?? ct;
                try
                {
                    using var request = BuildRequest(url);
                    using var response = await _http.SendAsync(request, token).ConfigureAwait(false);
                    var status = (int)response.StatusCode;

                    if (response.IsSuccessStatusCode)
                    {
                        var body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                        var mediaType = response.Content.Headers.ContentType?.MediaType;
                        if (mediaType == null || !mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
                            throw new NbaApiException($"{endpoint} returned HTML instead of JSON");
                        return body;
                    }

                    failure = new NbaApiException($"HTTP {status} from {endpoint}", status);
                    if (status != 429 && status < 500) throw failure; // 4xx other than 429: not retryable
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException ex) // request timeout (the HttpClient's or the attempt's own)
                {
                    failure = new NbaApiException($"Request to {endpoint} timed out", null, ex);
                }
                catch (HttpRequestException ex)
                {
                    failure = new NbaApiException($"Network error calling {endpoint}: {ex.Message}", null, ex);
                }

                if (attempt >= retries) throw failure;
                await _delay(Backoff[attempt], ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WaitForPacingAsync(CancellationToken ct)
    {
        if (_lastAttemptStamp is not { } last) return;
        var remaining = _minInterval - _time.GetElapsedTime(last);
        if (remaining > TimeSpan.Zero)
            await _delay(remaining, ct).ConfigureAwait(false);
    }

    private static string BuildUrl(string endpoint, IReadOnlyDictionary<string, string> parameters)
    {
        var query = string.Join("&", parameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return query.Length == 0 ? BaseUrl + endpoint : $"{BaseUrl}{endpoint}?{query}";
    }

    // Headers mirror nba_api's STATS_HEADERS. Host and Accept-Encoding are left to HttpClient.
    private static HttpRequestMessage BuildRequest(string url)
    {
        var r = new HttpRequestMessage(HttpMethod.Get, url);
        var h = r.Headers;
        h.TryAddWithoutValidation("User-Agent", UserAgent);
        h.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        h.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.5");
        h.TryAddWithoutValidation("Referer", "https://www.nba.com/");
        h.TryAddWithoutValidation("Origin", "https://www.nba.com");
        h.TryAddWithoutValidation("Pragma", "no-cache");
        h.TryAddWithoutValidation("Cache-Control", "no-cache");
        h.TryAddWithoutValidation("Sec-Ch-Ua", "\"Not:A-Brand\";v=\"99\", \"Google Chrome\";v=\"145\", \"Chromium\";v=\"145\"");
        h.TryAddWithoutValidation("Sec-Ch-Ua-Mobile", "?0");
        h.TryAddWithoutValidation("Sec-Fetch-Dest", "empty");
        return r;
    }

    internal static IReadOnlyList<StatsTable> Parse(string endpoint, string? mediaType, string body)
    {
        if (mediaType == null || !mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
            throw new NbaApiException($"{endpoint} returned HTML instead of JSON");

        try
        {
            // One clone of the whole document outlives the pooled original; rows reference into it.
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement.Clone();
            var tables = new List<StatsTable>();

            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("resultSets", out var sets))
            {
                if (sets.ValueKind == JsonValueKind.Array)
                    foreach (var s in sets.EnumerateArray()) tables.Add(ParseTable(endpoint, s));
                else if (sets.ValueKind == JsonValueKind.Object)
                    tables.Add(ParseTable(endpoint, sets));
                else
                    throw new NbaApiException($"{endpoint} response has an unexpected resultSets");
            }
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("resultSet", out var single)
                     && single.ValueKind == JsonValueKind.Object)
            {
                tables.Add(ParseTable(endpoint, single));
            }
            else
            {
                throw new NbaApiException($"{endpoint} response has no resultSets");
            }
            return tables;
        }
        catch (JsonException ex)
        {
            throw new NbaApiException($"{endpoint} returned invalid JSON", null, ex);
        }
        catch (InvalidOperationException ex) // wrong JSON shape
        {
            throw new NbaApiException($"{endpoint} returned an unexpected JSON shape", null, ex);
        }
    }

    private static StatsTable ParseTable(string endpoint, JsonElement set)
    {
        var name = set.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : endpoint;
        if (!set.TryGetProperty("headers", out var hs) || hs.ValueKind != JsonValueKind.Array
            || !set.TryGetProperty("rowSet", out var rs) || rs.ValueKind != JsonValueKind.Array)
            throw new NbaApiException($"{endpoint} result set '{name}' is missing headers or rowSet");

        var headers = hs.EnumerateArray().Select(h => h.GetString() ?? "").ToList();
        var rows = new List<JsonElement[]>();
        foreach (var r in rs.EnumerateArray())
            rows.Add(r.EnumerateArray().ToArray());
        return new StatsTable(name, headers, rows);
    }
}
