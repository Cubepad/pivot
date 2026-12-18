using System.Net;
using System.Text;

namespace Pivot.Core.Tests.Fakes;

public sealed record RecordedRequest(Uri Url, HttpMethod Method, Dictionary<string, string> Headers);

/// <summary>Scripted handler: returns queued responses (or throws queued exceptions) and records each request.</summary>
public sealed class FakeHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> _queue = new();
    public List<RecordedRequest> Requests { get; } = new();

    public FakeHandler Enqueue(HttpStatusCode status, string body, string contentType = "application/json")
    {
        _queue.Enqueue(() => new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType)
        });
        return this;
    }

    public FakeHandler EnqueueFactory(Func<HttpResponseMessage> factory)
    {
        _queue.Enqueue(factory);
        return this;
    }

    public FakeHandler EnqueueException(Exception ex)
    {
        _queue.Enqueue(() => throw ex);
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in request.Headers) headers[h.Key] = string.Join(", ", h.Value);
        Requests.Add(new RecordedRequest(request.RequestUri!, request.Method, headers));

        if (_queue.Count == 0)
            throw new InvalidOperationException($"FakeHandler: no queued response for request #{Requests.Count} ({request.RequestUri})");
        return Task.FromResult(_queue.Dequeue()());
    }
}
