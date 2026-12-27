using System.Diagnostics;
using System.Globalization;
using Microsoft.Windows.AppLifecycle;
using Pivot.Core.Layout;

namespace Pivot.App;

/// <summary>The score popup as one copy of Pivot hands it to the next.</summary>
/// <param name="OverSince">Since when it has been left alone after its game, see <see cref="Pivot.Core.Live.PopupRest"/>.</param>
/// <param name="IsLive">The game has a live score, which the next copy must have too before it shows itself.</param>
/// <param name="Hints">What it knows of the other games it mentions, see <see cref="Pivot.Core.Live.PopupHints.State"/>.</param>
internal sealed record PopupState(string GameId, Place At, DateTimeOffset? OverSince, bool IsLive, string Hints);

/// <summary>
/// Pivot starting itself again as the score popup alone. The new copy prepares its popup and says so; told to go on, it shows it over
/// the old one's; and once the old one has let go it is the Pivot that runs. Until then the old one can still call it off.
/// </summary>
internal sealed record LightRestart(PopupState Popup, string Name)
{
    private const string Flag = "--score-popup";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>What this copy was started for; null for an ordinary start.</summary>
    public static LightRestart? From(string[] args)
    {
        if (args is not [_, Flag, var game, var x, var y, var w, var h, var over, var live, var hints, var name]) return null;
        return Number(x) is { } px && Number(y) is { } py && Number(w) is { } pw && Number(h) is { } ph
            ? new(new(game, new(px, py, pw, ph), long.TryParse(over, CultureInfo.InvariantCulture, out var s) ? DateTimeOffset.FromUnixTimeSeconds(s) : null, live == "live", hints), name)
            : null;

        static int? Number(string s) => int.TryParse(s, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    private static EventWaitHandle Signal(string name, string what) => new(false, EventResetMode.ManualReset, $"{name}-{what}");

    /// <summary>Starts the new copy and waits until its popup has taken this one's place. False when that didn't happen: this copy then stays.</summary>
    /// <param name="stillFine">Whether the popup is still as it was handed over, and nobody has come back to Pivot.</param>
    public static async Task<bool> StartAsync(PopupState popup, Func<bool> stillFine)
    {
        var name = $"Pivot-{Guid.NewGuid():N}";
        using EventWaitHandle ready = Signal(name, "ready"), go = Signal(name, "go"), shown = Signal(name, "shown"), free = Signal(name, "free");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        var at = popup.At;
        foreach (var arg in new[]
        {
            Flag, popup.GameId, Text(at.X), Text(at.Y), Text(at.Width), Text(at.Height),
            popup.OverSince is { } over ? Text(over.ToUnixTimeSeconds()) : "-", popup.IsLive ? "live" : "-", popup.Hints, name,
        }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start);
        if (process is null) return false;

        if (await Said(ready) && stillFine())
        {
            go.Set();
            if (await Said(shown) && stillFine())
            {
                AppInstance.GetCurrent().UnregisterKey();
                free.Set();
                await Task.Delay(300); // the new copy hears it before this one goes
                return true;
            }
        }
        try { process.Kill(); }
        catch (Exception) { /* already gone */ }
        return false;

        static string Text(long n) => n.ToString(CultureInfo.InvariantCulture);

        Task<bool> Said(EventWaitHandle signal) => Task.Run(() =>
        {
            for (var since = Stopwatch.StartNew(); since.Elapsed < Patience && !process.HasExited;)
                if (signal.WaitOne(100)) return true;
            return false;
        });
    }

    /// <summary>In the new copy, with its popup ready: whether it may show it. Not when the old copy has given up or gone.</summary>
    public Task<bool> MayShowAsync() => Task.Run(() => Say("ready") && Hear("go", Patience));

    /// <summary>In the new copy, with its popup on screen: waits until the old one has let go.</summary>
    public Task TakeOverAsync() => Task.Run(() => Say("shown") && Hear("free", TimeSpan.FromSeconds(3)));

    private bool Say(string what)
    {
        if (!EventWaitHandle.TryOpenExisting($"{Name}-{what}", out var signal)) return false;
        using (signal) return signal.Set();
    }

    private bool Hear(string what, TimeSpan patience)
    {
        if (!EventWaitHandle.TryOpenExisting($"{Name}-{what}", out var signal)) return false;
        using (signal) return signal.WaitOne(patience);
    }
}
