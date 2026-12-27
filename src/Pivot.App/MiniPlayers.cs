using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Pivot.App.Views;
using Pivot.Core;
using Pivot.Core.Games;
using Pivot.Core.Layout;
using Pivot.Core.Live;
using Pivot.Core.Shots;
using Pivot.Core.ViewModels;

namespace Pivot.App;

/// <summary>A small window that follows a game.</summary>
public interface IGameWindow
{
    Window Window { get; }

    /// <summary>Takes over the game as it is now.</summary>
    /// <param name="hasCharts">False for a season from before NBA.com's shot charts.</param>
    void Show(GameViewModel game, GameShots shots, bool hasCharts);
}

/// <summary>
/// The small windows: any number of mini players and one score popup. Those of one game share its view model, so a game is followed
/// once however many are open. They go on while the main window is minimised or closed; the app ends with the last of them.
/// </summary>
/// <param name="choices">The games the popup's menu offers.</param>
/// <param name="today">The day's games, for the one the popup mentions.</param>
public sealed class MiniPlayers(Func<GameViewModel> newGame, ShotChartService shots, ShellViewModel shell, LiveScores live, AppSettings settings,
    Func<IReadOnlyList<ScoreChoice>> choices, Func<IReadOnlyList<HintGame>> today)
{
    private static readonly TimeSpan AskAgain = TimeSpan.FromMinutes(2);

    private sealed class Followed(GameViewModel game, GameShots shots)
    {
        public GameViewModel Game { get; } = game;
        public GameShots Shots { get; } = shots;
        public List<IGameWindow> Windows { get; } = [];
        public bool Queued { get; set; }
        public DateTimeOffset AskedAt { get; set; }
        public PropertyChangedEventHandler? Changed { get; set; }
    }

    private readonly Dictionary<string, Followed> _games = new();
    private DispatcherQueueTimer? _timer;
    private (ScoreWindow Window, string GameId)? _score;
    private readonly PopupRest _rest = new();
    private readonly PopupHints _hints = new();

    /// <summary>The score popup was clicked: its game's page is wanted.</summary>
    public event Action<string>? GameWanted;

    /// <summary>The last small window has closed.</summary>
    public event Action? AllClosed;

    /// <summary>Whether the main window is closed, which with a small window open only hides it.</summary>
    public Func<bool> MainIsHidden { get; set; } = () => false;

    /// <summary>Pivot runs as the score popup alone, without a main window.</summary>
    public bool IsAlone { get; set; }

    /// <summary>A small window is open, whether or not it can be seen.</summary>
    public bool AnyOpen => _games.Count > 0;

    /// <summary>A small window is on screen: live scores are needed even when the main window isn't.</summary>
    public bool AnyVisible => _games.Values.Any(IsVisible);

    private static bool IsVisible(Followed f) => f.Windows.Any(w => w.Window.Visible);

    /// <summary>Opens a player's window, or brings back the one that is open.</summary>
    public void Open(string gameId, int playerId, string name, AppWindow near)
    {
        if (!_games.TryGetValue(gameId, out var followed)) followed = Follow(gameId);
        if (followed.Windows.OfType<MiniPlayerWindow>().FirstOrDefault(w => w.PlayerId == playerId) is { } open)
        {
            open.BringBack();
            return;
        }
        var taken = Taken();
        var window = new MiniPlayerWindow(playerId, name, settings);
        followed.Windows.Add(window);
        window.Closed += (_, _) => Leave(gameId, followed, window);
        window.VisibilityChanged += (_, e) => { if (e.Visible) Tick(); };
        Render(followed);
        window.ShowNear(near, taken);
        Tick();
    }

    /// <summary>Shows a game's score in the popup: a new one, or the one that is open, in its place.</summary>
    public void OpenScore(string gameId, AppWindow near)
    {
        if (_score is { } open)
        {
            SwitchScore(gameId);
            open.Window.BringBack();
            return;
        }
        var (window, followed) = NewScore(gameId);
        _rest.Touch();
        Render(followed);
        Mention();
        window.ShowNear(near);
        Tick();
    }

    private (ScoreWindow Window, Followed Followed) NewScore(string gameId)
    {
        if (!_games.TryGetValue(gameId, out var followed)) followed = Follow(gameId);
        var window = new ScoreWindow(settings, choices, () => Taken(but: _score?.Window), () => IsAlone);
        window.Used += _rest.Touch;
        followed.Windows.Add(window);
        _score = (window, gameId);
        window.OpenWanted += id => GameWanted?.Invoke(id);
        window.SwitchWanted += SwitchScore;
        window.HintHidden += id =>
        {
            _hints.Hide(id);
            Mention();
        };
        settings.PropertyChanged += OnSettingChanged;
        window.Closed += (_, _) =>
        {
            settings.PropertyChanged -= OnSettingChanged;
            if (_score is not { } score) return;
            _score = null;
            Leave(score.GameId, _games[score.GameId], window);
        };
        window.VisibilityChanged += (_, e) => { if (e.Visible) Tick(); };
        return (window, followed);
    }

    /// <summary>The popup as another copy of Pivot could take it over: only when it is the one small window, and nobody is using it.</summary>
    internal PopupState? OnlyScore() =>
        _score is { } score && score.Window.Visible && !score.Window.InUse && _games.Values.Sum(f => f.Windows.Count) == 1
            ? new(score.GameId, score.Window.At, _rest.Since, live.Games.ContainsKey(score.GameId), _hints.State) : null;

    /// <summary>Makes the popup of another copy of Pivot, not shown yet. False when it couldn't show what that one does.</summary>
    internal async Task<bool> PrepareAsync(PopupState popup)
    {
        var (_, followed) = NewScore(popup.GameId);
        _rest.GoOn(popup.OverSince);
        _hints.GoOn(popup.Hints);
        await Task.WhenAny(FillAsync(), Task.Delay(TimeSpan.FromSeconds(6)));
        Render(followed);
        Mention();
        return !popup.IsLive || live.Games.ContainsKey(popup.GameId);

        async Task FillAsync()
        {
            await live.TickAsync();
            followed.Game.ShowLive();
            await TickAsync(followed);
        }
    }

    /// <summary>Shows the popup made by <see cref="PrepareAsync"/> in the place of the other one.</summary>
    internal Task ShowPreparedAsync(PopupState popup) => _score?.Window.ShowAtAsync(popup.At) ?? Task.CompletedTask;

    private void SwitchScore(string gameId)
    {
        _rest.Touch();
        if (_score is not { } score || score.GameId == gameId) return;
        if (!_games.TryGetValue(gameId, out var followed)) followed = Follow(gameId);
        followed.Windows.Add(score.Window);
        _score = (score.Window, gameId);
        Leave(score.GameId, _games[score.GameId], score.Window); // after the new game is there, or it would be the last one
        Render(followed);
        Mention();
        Tick();
    }

    public void CloseAll()
    {
        foreach (var window in _games.Values.SelectMany(f => f.Windows).ToList()) window.Window.Close();
    }

    /// <summary>Where the open windows are.</summary>
    private List<Place> Taken(IGameWindow? but = null) => _games.Values.SelectMany(f => f.Windows).Where(w => w.Window.Visible && w != but).Select(w => w.Window.AppWindow)
        .Select(w => new Place(w.Position.X, w.Position.Y, w.Size.Width, w.Size.Height)).ToList();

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
            _timer.Tick += (_, _) =>
            {
                Tick();
                Mention();
                CloseForgotten();
            };
            _timer.Start();
        }
        return followed;
    }

    private void Leave(string gameId, Followed followed, IGameWindow window)
    {
        followed.Windows.Remove(window);
        if (followed.Windows.Count > 0 || !_games.Remove(gameId)) return;
        followed.Game.PropertyChanged -= followed.Changed;
        if (_games.Count > 0) return;
        shell.SyncCompleted -= OnSyncCompleted;
        live.Changed -= OnLiveChanged;
        _timer?.Stop();
        _timer = null;
        AllClosed?.Invoke();
    }

    private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettings.CloseGames) or nameof(AppSettings.NextGame)) Mention();
    }

    /// <summary>Has the popup mention another game worth switching to, if there is one now.</summary>
    private void Mention()
    {
        if (_score is not { } score) return;
        try { score.Window.ShowHint(_hints.Look(today(), score.GameId, score.Window.IsOver, DateTimeOffset.UtcNow, settings.CloseGames, settings.NextGame)); }
        catch (Exception ex) { App.Log(ex, "Looking for another game for the score popup failed"); }
    }

    /// <summary>A popup left open long after its game would keep Pivot running all night. A sync finishes first.</summary>
    private void CloseForgotten()
    {
        if (_score is { } score && _rest.IsOver(DateTimeOffset.UtcNow, score.Window.IsOver && MainIsHidden()) && !shell.IsSyncing) score.Window.Close();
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

    private void OnLiveChanged(object? sender, EventArgs e)
    {
        ForEach(g => g.ShowLive());
        Mention();
    }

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
        if (followed.Game.Game is not { } game || !HasCharts(followed) || !followed.Windows.OfType<MiniPlayerWindow>().Any()) return;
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
