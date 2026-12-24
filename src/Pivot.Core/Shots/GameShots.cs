namespace Pivot.Core.Shots;

/// <summary>A game's shots for a page or a mini player: ESPN's while it is on, then NBA.com's. Used from one thread.</summary>
public sealed class GameShots(ShotChartService service)
{
    private bool _loading;

    /// <summary>Null until there is something to show.</summary>
    public ShotChart? Chart { get; private set; }

    /// <summary><see cref="Chart"/> is ESPN's.</summary>
    public bool IsLive { get; private set; }

    /// <summary>What there is to say about the chart; empty when it is complete.</summary>
    public string Note { get; private set; } = "";

    /// <summary>All of NBA.com's shots are here.</summary>
    public bool IsSettled => Chart is { Missing: 0 } && !IsLive;

    /// <param name="live">The shots so far of a game without a result; null once it has one, and only then NBA.com is asked.</param>
    /// <returns>Whether <see cref="Chart"/> or <see cref="Note"/> may have changed.</returns>
    public async Task<bool> UpdateAsync(string gameId, ShotChart? live)
    {
        if (live is not null)
        {
            if (ReferenceEquals(live, Chart)) return false;
            (Chart, IsLive) = (live, true);
            Note = live.Shots.Count == 0 ? "The shots appear once someone has taken one." : "Shots so far, from ESPN. NBA.com's more exact ones replace them after the game.";
            return true;
        }
        if (_loading || IsSettled) return false;
        _loading = true;
        ShotChart? chart;
        try { chart = await service.GetGameAsync(gameId, CancellationToken.None); }
        finally { _loading = false; }
        if (IsLive && chart is not { Shots.Count: > 0 }) return false; // ESPN's stay until NBA.com has them
        (Chart, IsLive) = (chart ?? Chart, false);
        Note = Chart is null ? "Couldn't get the shots from NBA.com. Check your connection, then open this tab again."
            : Chart.Shots.Count == 0 ? "NBA.com hasn't listed this game's shots yet."
            : Chart.Missing > 0 ? $"NBA.com hasn't listed {(Chart.Missing == 1 ? "1 shot" : $"{Chart.Missing} shots")} yet." : "";
        return true;
    }
}
