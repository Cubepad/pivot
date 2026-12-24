using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Pivot.App.Views;
using Pivot.Core;
using Pivot.Core.Games;
using Pivot.Core.Live;
using Pivot.Core.Shots;
using Pivot.Core.ViewModels;

namespace Pivot.App;

/// <summary>
/// The mini player windows. Players of one game share its view model, so a game is followed once however many are open. They go on
/// while the main window is minimised, and close with it.
/// </summary>
public sealed class MiniPlayers(Func<GameViewModel> newGame, ShotChartService shots, ShellViewModel shell, LiveScores live, AppSettings settings)
{
    private static readonly TimeSpan AskAgain = TimeSpan.FromMinutes(2);

    private sealed class Followed(GameViewModel game, GameShots shots)
    {
        public GameViewModel Game { get; } = game;
        public GameShots Shots { get; } = shots;
        public List<MiniPlayerWindow> Windows { get; } = [];
        public bool Queued { get; set; }
        public DateTimeOffset AskedAt { get; set; }
        public PropertyChangedEventHandler? Changed { get; set; }
    }

    private readonly Dictionary<string, Followed> _games = new();
    private DispatcherQueueTimer? _timer;

    /// <summary>A mini player is on screen: live scores are needed even when the main window isn't.</summary>
    public bool AnyVisible => _games.Values.Any(IsVisible);

    private static bool IsVisible(Followed f) => f.Windows.Any(w => w.Visible);

    /// <summary>Opens a player's window, or brings back the one that is open.</summary>
    public void Open(string gameId, int playerId, string name, AppWindow near)
    {
        if (!_games.TryGetValue(gameId, out var followed)) followed = Follow(gameId);
        if (followed.Windows.FirstOrDefault(w => w.PlayerId == playerId) is { } open)
        {
            open.BringBack();
            return;
        }
        var others = _games.Values.SelectMany(f => f.Windows).ToList();
        var window = new MiniPlayerWindow(playerId, name, settings);
        followed.Windows.Add(window);
        window.Closed += (_, _) => Leave(gameId, followed, window);
        window.VisibilityChanged += (_, e) => { if (e.Visible) Tick(); };
        Render(followed);
        window.ShowNear(near, others);
        Tick();
    }

    public void CloseAll()
    {
        foreach (var window in _games.Values.SelectMany(f => f.Windows).ToList()) window.Close();
    }

    private Followed Follow(string gameId)
    {
        var followed = new Followed(newGame(), new GameShots(shots));
        followed.Game.Load(gameId);
        followed.Changed = (_, _) => Queue(followed);
        followed.Game.PropertyChanged += followed.Changed;
        _games[gameId] = followed;
        if (_games.Count == 1)
        {
            shell.SyncCompleted += OnSyncCompleted;
            live.Changed += OnLiveChanged;
            _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _timer.Interval = LiveBoxFeed.Interval;
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }
        return followed;
    }

    private void Leave(string gameId, Followed followed, MiniPlayerWindow window)
    {
        followed.Windows.Remove(window);
        if (followed.Windows.Count > 0 || !_games.Remove(gameId)) return;
        followed.Game.PropertyChanged -= followed.Changed;
        if (_games.Count > 0) return;
        shell.SyncCompleted -= OnSyncCompleted;
        live.Changed -= OnLiveChanged;
        _timer?.Stop();
        _timer = null;
    }

    // ---- Following ----

    private void Tick()
    {
        foreach (var followed in _games.Values.Where(IsVisible).ToList()) _ = TickAsync(followed);
    }

    private static async Task TickAsync(Followed followed)
    {
        try
        {
            await followed.Game.FollowAsync();
            await UpdateShots(followed);
        }
        catch (Exception ex) { App.Log(ex, "Following a game in a mini player failed"); }
    }

    /// <summary>A game that was live may have its result now.</summary>
    private void OnSyncCompleted(object? sender, EventArgs e) => ForEach(g => g.Refresh());

    private void OnLiveChanged(object? sender, EventArgs e) => ForEach(g => g.ShowLive());

    private void ForEach(Action<GameViewModel> act)
    {
        foreach (var followed in _games.Values.ToList())
        {
            try { act(followed.Game); }
            catch (Exception ex) { App.Log(ex, "Refreshing a mini player failed"); }
        }
    }

    /// <summary>One look at the game after all its properties have changed.</summary>
    private static void Queue(Followed followed)
    {
        if (followed.Queued) return;
        followed.Queued = true;
        DispatcherQueue.GetForCurrentThread().TryEnqueue(() =>
        {
            followed.Queued = false;
            Render(followed);
            _ = UpdateShotsSafely(followed);
        });

        static async Task UpdateShotsSafely(Followed followed)
        {
            try { await UpdateShots(followed); }
            catch (Exception ex) { App.Log(ex, "Showing a mini player's shots failed"); }
        }
    }

    private static bool HasCharts(Followed f) => f.Game.Game is not { } game || ShotChartService.Has(game.Season);

    private static async Task UpdateShots(Followed followed)
    {
        if (followed.Game.Game is not { } game || !HasCharts(followed)) return;
        if (followed.Game.LiveShots is null)
        {
            // NBA.com has the shots only after the game, sometimes a little later than the box score.
            if (!GameStatusText.Played(game) || followed.Shots.IsSettled || DateTimeOffset.UtcNow - followed.AskedAt < AskAgain) return;
            followed.AskedAt = DateTimeOffset.UtcNow;
        }
        if (await followed.Shots.UpdateAsync(game.GameId, followed.Game.LiveShots)) Render(followed);
    }

    private static void Render(Followed followed)
    {
        foreach (var window in followed.Windows) window.Show(followed.Game, followed.Shots, HasCharts(followed));
    }
}
