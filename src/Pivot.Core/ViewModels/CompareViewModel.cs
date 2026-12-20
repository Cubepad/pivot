using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;
using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Players;
using Pivot.Core.Stats;

namespace Pivot.Core.ViewModels;

/// <summary>A player picked for comparison. <paramref name="Years"/> reads like "2003–2026".</summary>
public record PlayerChip(int PlayerId, string Name, string Years);

/// <summary>
/// Compares up to 4 players in three modes. Reads SQLite only; bios are fetched on demand in Career mode.
/// Each player's games are read once (when added, on <see cref="Load"/> and on <see cref="Refresh"/>) and kept in memory,
/// so switching mode, view, season or chart stat never touches the database. Database failures never throw:
/// they show in <see cref="Message"/>.
/// </summary>
public partial class CompareViewModel : ObservableObject
{
    public const int MaxPlayers = 4;
    private const string ModeSetting = "compare.mode";

    private readonly Func<PivotDb> _openDb;
    private readonly PlayerBioService _bios;
    private readonly Func<DateOnly> _today;
    private readonly Action<Action> _dispatch;
    // Ruling R17: a bio fetch is remembered only once it succeeds; a failed (null) one is dropped so the next trigger retries it.
    private readonly Dictionary<int, Task<PlayerBio?>> _bioTasks = new(); // in flight, or succeeded
    private readonly HashSet<int> _biosApplied = new(); // succeeded and applied to the cache
    private readonly Dictionary<int, ComparedPlayer?> _cache = new(); // null: the id isn't in players
    private LeagueAverages? _league; // read with the players' games; null until then
    // Everything below runs on the UI thread in the app; the lock only keeps tests with an inline dispatcher safe.
    private readonly object _gate = new();
    private bool _suppress;
    private string _validMode = "Season";

    public IReadOnlyList<string> Seasons { get; }

    public ObservableCollection<PlayerChip> Players { get; } = new();

    /// <summary>"Season", "HeadToHead" or "Career". Remembered in the <c>compare.mode</c> setting.</summary>
    [ObservableProperty]
    public partial string Mode { get; set; } = "Season";

    [ObservableProperty]
    public partial StatView View { get; set; } = StatView.PerGame;

    [ObservableProperty]
    public partial string Season { get; set; }

    [ObservableProperty]
    public partial string ChartStat { get; set; } = "PTS";

    [ObservableProperty]
    public partial string CareerSeasonType { get; set; } = "Regular Season";

    [ObservableProperty]
    public partial SeasonResult? SeasonData { get; set; }

    [ObservableProperty]
    public partial HeadToHeadResult? H2HData { get; set; }

    [ObservableProperty]
    public partial CareerResult? CareerData { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    [ObservableProperty]
    public partial string? Message { get; set; }

    public CompareViewModel(Func<PivotDb> openDb, PlayerBioService bios, Func<DateOnly> today, Action<Action>? dispatch = null)
    {
        _openDb = openDb;
        _bios = bios;
        _today = today;
        _dispatch = dispatch ?? (a => a());
        Seasons = Pivot.Core.Seasons.All(today());
        Season = Pivot.Core.Seasons.Current(today());

        string? saved = null;
        try { using var db = openDb(); saved = db.GetSetting(ModeSetting); }
        catch (Exception) { /* a missing setting is not worth failing for */ }
        if (IsMode(saved))
        {
            _suppress = true;
            Mode = saved!;
            _suppress = false;
        }

        Players.CollectionChanged += OnPlayersChanged;
        Recalculate();
    }

    private static bool IsMode(string? m) => m is "Season" or "HeadToHead" or "Career";

    partial void OnModeChanged(string value)
    {
        if (!IsMode(value))
        {
            // Ignore an unknown mode: put the previous one back without persisting or recalculating.
            var wasSuppressed = _suppress;
            _suppress = true;
            Mode = _validMode;
            _suppress = wasSuppressed;
            return;
        }
        _validMode = value;
        if (_suppress) return;
        try { using var db = _openDb(); db.SetSetting(ModeSetting, value); }
        catch (Exception) { /* remembering the mode is best effort */ }
        if (value == "Career") StartBioLoad(); // first, so Recalculate knows ages are on their way
        Recalculate();
    }

    partial void OnViewChanged(StatView value) => RecalculateUnlessSuppressed();
    partial void OnSeasonChanged(string value) => RecalculateUnlessSuppressed();
    partial void OnChartStatChanged(string value) => RecalculateUnlessSuppressed();
    partial void OnCareerSeasonTypeChanged(string value) => RecalculateUnlessSuppressed();

    private void RecalculateUnlessSuppressed()
    {
        if (!_suppress && Season != null) Recalculate();
    }

    private void OnPlayersChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_suppress) return;
        if (Mode == "Career" && e.Action == NotifyCollectionChangedAction.Add) StartBioLoad();
        Recalculate();
    }

    /// <summary>False for a duplicate, a fifth player, an id that isn't in <c>players</c>, or a database failure (see <see cref="Message"/>).</summary>
    public bool AddPlayer(int playerId)
    {
        if (Players.Count >= MaxPlayers || Players.Any(p => p.PlayerId == playerId)) return false;
        Player? player;
        try
        {
            using var db = _openDb();
            player = db.GetPlayer(playerId);
        }
        catch (Exception ex) when (IsDbFailure(ex))
        {
            Message = ReadFailure(ex);
            return false;
        }
        if (player == null) return false;
        Players.Add(Chip(player));
        return true;
    }

    public void RemovePlayer(int playerId)
    {
        var chip = Players.FirstOrDefault(p => p.PlayerId == playerId);
        if (chip != null) Players.Remove(chip);
    }

    private static PlayerChip Chip(Player p) => new(p.PlayerId, p.Name, $"{p.FromYear}–{p.ToYear + 1}");

    private static bool IsDbFailure(Exception ex) => ex is SqliteException or IOException or UnauthorizedAccessException;

    private static string ReadFailure(Exception ex) => $"Couldn't read the database: {ex.Message}";

    /// <summary>Re-reads every player's games and birth date (after a sync), then recalculates.</summary>
    public void Refresh()
    {
        lock (_gate) { _cache.Clear(); _league = null; }
        if (Mode == "Career") StartBioLoad(); // a natural moment to retry bios that failed earlier
        Recalculate();
    }

    /// <summary>
    /// Recomputes the active mode's result; the other two results are cleared. Only players not yet in memory are read from SQLite.
    /// </summary>
    public void Recalculate()
    {
        lock (_gate)
        {
            if (Players.Count == 0)
            {
                SeasonData = null; H2HData = null; CareerData = null;
                IsEmpty = true;
                Message = "Pick players to compare";
                return;
            }

            List<ComparedPlayer> players;
            LeagueAverages league;
            try { (players, league) = ComparedPlayers(); }
            catch (Exception ex) when (IsDbFailure(ex))
            {
                SeasonData = null; H2HData = null; CareerData = null;
                IsEmpty = false;
                Message = ReadFailure(ex);
                return;
            }

            var messages = new List<string>();
            SeasonResult? season = null;
            HeadToHeadResult? h2h = null;
            CareerResult? career = null;
            switch (Mode)
            {
                case "HeadToHead":
                    h2h = Comparisons.HeadToHead(players, View, league);
                    if (players.Count < 2) messages.Add("Add another player for head-to-head");
                    else if (h2h.Games.Count == 0) messages.Add("These players never faced each other");
                    break;
                case "Career":
                    career = Comparisons.Career(players, View, CareerSeasonType, ChartStat, league);
                    if (career.PartialCareerPlayerIds.Count > 0) messages.Add("Career stats from 1996-97 on");
                    if (career.Axis == CareerAxis.SeasonOfCareer)
                        messages.Add(BiosLoading() ? "Loading ages…" : "Ages unavailable — showing season of career");
                    break;
                default:
                    season = Comparisons.ThisSeason(players, Season, View, ChartStat, league);
                    if (season.GamesPlayed.All(g => g == 0)) messages.Add($"No games for these players in {Season}");
                    break;
            }

            SeasonData = season;
            H2HData = h2h;
            CareerData = career;
            IsEmpty = false;
            Message = messages.Count == 0 ? null : string.Join(" · ", messages);
        }
    }

    /// <summary>
    /// The current players and the league averages from memory, reading from SQLite only what isn't loaded yet.
    /// Throws on database failure.
    /// </summary>
    private (List<ComparedPlayer> Players, LeagueAverages League) ComparedPlayers()
    {
        var ids = Players.Select(p => p.PlayerId).ToHashSet();
        foreach (var gone in _cache.Keys.Where(id => !ids.Contains(id)).ToList()) _cache.Remove(gone);

        var missing = Players.Where(p => !_cache.ContainsKey(p.PlayerId)).ToList();
        if (missing.Count > 0 || _league == null)
        {
            using var db = _openDb();
            _league ??= db.GetLeagueAverages();
            foreach (var chip in missing)
            {
                var p = db.GetPlayer(chip.PlayerId);
                _cache[chip.PlayerId] = p == null ? null : new ComparedPlayer(p.PlayerId, p.Name, p.FromYear,
                    db.GetPlayerGames(p.PlayerId), db.GetPlayerBio(p.PlayerId)?.BirthDate);
            }
        }
        return (Players.Select(c => _cache[c.PlayerId]).OfType<ComparedPlayer>().ToList(), _league);
    }

    /// <summary>A current player's bio fetch has started and its result isn't in yet.</summary>
    private bool BiosLoading() => Players.Any(p => _bioTasks.ContainsKey(p.PlayerId) && !_biosApplied.Contains(p.PlayerId));

    /// <summary>
    /// Fetches the bio of every player without a successful one, waits for all in-flight fetches, then applies the birth dates
    /// and recalculates through the dispatcher (always, so awaiting this guarantees the VM reflects the bios).
    /// Never throws: a failed bio leaves that player without a birth date and is retried on the next call.
    /// </summary>
    public async Task LoadBiosAsync()
    {
        var waits = new List<(int Id, Task<PlayerBio?> Task)>();
        lock (_gate)
        {
            foreach (var chip in Players.ToList())
            {
                if (!_bioTasks.TryGetValue(chip.PlayerId, out var task))
                {
                    task = FetchBioAsync(chip.PlayerId);
                    _bioTasks[chip.PlayerId] = task;
                }
                waits.Add((chip.PlayerId, task));
            }
        }
        await Task.WhenAll(waits.Select(w => w.Task)).ConfigureAwait(false);
        _dispatch(() =>
        {
            lock (_gate)
            {
                foreach (var (id, task) in waits)
                {
                    var bio = task.Result; // completed, and FetchBioAsync never faults
                    if (bio == null)
                    {
                        // Forget the failure so the next trigger retries it (unless a newer attempt replaced it).
                        if (_bioTasks.TryGetValue(id, out var current) && ReferenceEquals(current, task)) _bioTasks.Remove(id);
                        continue;
                    }
                    _biosApplied.Add(id);
                    if (bio.PlayerId == id && _cache.TryGetValue(id, out var cached) && cached != null)
                        _cache[id] = cached with { BirthDate = bio.BirthDate };
                }
                Recalculate();
            }
        });
    }

    private async Task<PlayerBio?> FetchBioAsync(int playerId)
    {
        try { return await _bios.GetAsync(playerId, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception) { return null; /* the service never throws for us; stay safe anyway */ }
    }

    private void StartBioLoad() => _ = LoadBiosQuietlyAsync();

    private async Task LoadBiosQuietlyAsync()
    {
        try { await LoadBiosAsync().ConfigureAwait(false); }
        catch (Exception) { /* fire-and-forget must never leave an unobserved exception */ }
    }

    private static readonly HashSet<string> NameSuffixes = new(StringComparer.OrdinalIgnoreCase)
        { "Jr.", "Jr", "Sr.", "Sr", "II", "III", "IV", "V" };

    /// <summary>"Jaren Jackson Jr." → "Jackson": the last word that isn't a suffix.</summary>
    private static string LastName(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.LastOrDefault(w => !NameSuffixes.Contains(w)) ?? words.LastOrDefault() ?? name;
    }

    /// <summary>Saves the players and mode. Returns the new id, or 0 when there are no players or the database fails (see <see cref="Message"/>).</summary>
    public long Save(string? name)
    {
        if (Players.Count == 0) return 0;
        var finalName = string.IsNullOrWhiteSpace(name)
            ? string.Join(" vs ", Players.Select(p => LastName(p.Name)))
            : name.Trim();
        try
        {
            using var db = _openDb();
            return db.SaveComparison(finalName, Players.Select(p => p.PlayerId).ToList(), Mode, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (IsDbFailure(ex))
        {
            Message = $"Couldn't save: {ex.Message}";
            return 0;
        }
    }

    /// <summary>
    /// Replaces the players and mode with a saved comparison, re-reading their games and recalculating once.
    /// On a database failure the current comparison stays and <see cref="Message"/> says why.
    /// </summary>
    public void Load(SavedComparison saved)
    {
        var chips = new List<PlayerChip>();
        try
        {
            using var db = _openDb();
            foreach (var id in saved.PlayerIds)
            {
                if (chips.Count >= MaxPlayers || chips.Any(c => c.PlayerId == id)) continue;
                if (db.GetPlayer(id) is { } p) chips.Add(Chip(p));
            }
        }
        catch (Exception ex) when (IsDbFailure(ex))
        {
            Message = ReadFailure(ex);
            return;
        }

        _suppress = true;
        try
        {
            Players.Clear();
            foreach (var chip in chips) Players.Add(chip);
            if (IsMode(saved.Mode)) Mode = saved.Mode;
        }
        finally { _suppress = false; }

        lock (_gate) { _cache.Clear(); _league = null; }
        try { using var db = _openDb(); db.SetSetting(ModeSetting, Mode); }
        catch (Exception) { /* remembering the mode is best effort */ }
        if (Mode == "Career") StartBioLoad();
        Recalculate();
    }
}
