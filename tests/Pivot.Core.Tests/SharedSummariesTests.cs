using Pivot.Core.Live;

namespace Pivot.Core.Tests;

public sealed class SharedSummariesTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 20, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly List<string> _asked = [];

    [Fact]
    public async Task Followers_of_a_game_share_an_answer_for_a_few_seconds()
    {
        var shared = new SharedSummaries((id, _) => { _asked.Add(id); return Task.FromResult<LiveBox?>(null); }, _clock);
        await shared.GetAsync("1");
        _clock.Now += SharedSummaries.Keep - TimeSpan.FromSeconds(1);
        await shared.GetAsync("1");
        await shared.GetAsync("2");
        Assert.Equal(["1", "2"], _asked);
        _clock.Now += TimeSpan.FromSeconds(1);
        await shared.GetAsync("1");
        Assert.Equal(["1", "2", "1"], _asked);
    }

    [Fact]
    public async Task Leaving_doesnt_take_the_answer_from_the_others()
    {
        var answer = new TaskCompletionSource<LiveBox?>();
        var shared = new SharedSummaries((id, _) => { _asked.Add(id); return answer.Task; }, _clock);
        using var gone = new CancellationTokenSource();
        var (first, second) = (shared.GetAsync("1", gone.Token), shared.GetAsync("1"));
        gone.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        answer.SetResult(null);
        Assert.Null(await second);
        Assert.Single(_asked);
    }

    [Fact]
    public async Task A_failure_is_shared_too_and_then_asked_again()
    {
        var shared = new SharedSummaries((id, _) => { _asked.Add(id); return Task.FromException<LiveBox?>(new HttpRequestException("no")); }, _clock);
        await Assert.ThrowsAsync<HttpRequestException>(() => shared.GetAsync("1"));
        await Assert.ThrowsAsync<HttpRequestException>(() => shared.GetAsync("1"));
        Assert.Single(_asked);
        _clock.Now += SharedSummaries.Keep;
        await Assert.ThrowsAsync<HttpRequestException>(() => shared.GetAsync("1"));
        Assert.Equal(2, _asked.Count);
    }
}
