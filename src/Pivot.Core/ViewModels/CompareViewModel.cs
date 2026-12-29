using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;
using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Players;
using Pivot.Core.SeasonFeeds;
using Pivot.Core.Stats;

namespace Pivot.Core.ViewModels;

/// <summary>A player picked for comparison. <paramref name="Years"/> reads like "2003–2026".</summary>
/// <param name="Season">The season this player is compared in ("This season" mode).</param>
/// <param name="Seasons">The seasons in which the player has Regular Season games, newest first; empty when there are none.</param>
public record PlayerChip(int PlayerId, string Name, string Years, string Season, IReadOnlyList<string> Seasons);

/// <summary>The team a compared player is shown with; <paramref name="TeamId"/> is 0 without any games.</summary>
public sealed record PlayerTeam(int TeamId, string Season, string Abbreviation);

/// <summary>
/// Compares up to 4 players in three modes. Reads SQLite only; bios are fetched on demand in Career mode.
/// Each player's games are read once (when added, on <see cref="Load"/> and on <see cref="Refresh"/>) and kept in memory,
/// so switching mode, view, a player's season or chart stat never touches the database. Database failures never throw:
/// they show in <see cref="Message"/>.
/// </summary>
public partial class CompareViewModel : ObservableObject
{
    public const int MaxPlayers = 4;
    private const string ModeSetting = "compare.mode";
    private const string Regular = "Regular Season";

    private readonly Func<PivotDb> _openDb;
    private readonly PlayerBioService _bios;
    private readonly string _currentSeason;
    private readonly DateOnly _started;
    private readonly Action<Action> _dispatch;
    // Ruling R17: a bio fetch is remembered only once it succeeds; a failed (null) one is dropped so the next trigger retries it.
    private readonly Dictionary<int, Task<PlayerBio?>> _bioTasks = new(); // in flight, or succeeded
    private readonly HashSet<int> _biosApplied = new(); // succeeded and applied to the cache
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int TeamId, string Season), string> _abbreviations = new();
    private readonly Dictionary<int, ComparedPlayer?> _cache = new(); // null: the id isn't in players
    private readonly SeasonFeedService? _feeds;
    private readonly Dictionary<string, IReadOnlyDictionary<int, PlayerRatings>> _ratings = new(); // by season
    private readonly HashSet<string> _ratingsRequested = [];
    private readonly LeagueAveragesCache _leagues; // shared; the app invalidates it after a sync
    // Everything below runs on the UI thread in the app; the lock only keeps tests with an inline dispatcher safe.
    private readonly object _gate = new();
    private bool _suppress;
    private string _validMode = "Season";

    public ObservableCollection<PlayerChip> Players { get; } = new();

    /// <summary>
    /// Each player's team, aligned with <see cref="Players"/>: in the chosen season, in the latest shared game (head-to-head), or
    /// the one they played most games for (career). Set before the results.
    /// </summary>
    public IReadOnlyList<PlayerTeam> Teams { get; private set; } = [];

    /// <summary>"Season", "HeadToHead" or "Career". Remembered in the <c>compare.mode</c> setting.</summary>
    [ObservableProperty]
    public partial string Mode { get; set; } = "Season";

    [ObservableProperty]
    public partial StatView View { get; set; } = StatView.PerGame;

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

    public CompareViewModel(Func<PivotDb> openDb, PlayerBioService bios, Func<DateOnly> today, Action<Action>? dispatch = null,
        LeagueAveragesCache? leagues = null, SeasonFeedService? feeds = null)
    {
        _feeds = feeds;
        _openDb = openDb;
        _leagues = leagues ?? new LeagueAveragesCache();
        _bios = bios;
        _dispatch = dispatch ?? (a => a());
        _started = today();
        _currentSeason = Seasons.Current(_started);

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
    partial void OnChartStatChanged(string value) => RecalculateUnlessSuppressed();
    partial void OnCareerSeasonTypeChanged(string value) => RecalculateUnlessSuppressed();

    private void RecalculateUnlessSuppressed()
    {
        if (!_suppress) Recalculate();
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
        ComparedPlayer compared;
        try
        {
            using var db = _openDb();
            player = db.GetPlayer(playerId);
            if (player == null) return false;
            compared = Read(db, player); // read once: the chip's seasons come from it, and Recalculate reuses it
        }
        catch (Exception ex) when (IsDbFailure(ex))
        {
            Message = ReadFailure(ex);
            return false;
        }
        lock (_gate) _cache[playerId] = compared;
        Players.Add(Chip(player, compared.Games, null));
        return true;
    }

    /// <summary>
    /// Compares this player in <paramref name="season"/>: replaces their chip in place and recalculates.
    /// Ignored for a player not in the comparison, a season not in their <see cref="PlayerChip.Seasons"/>, or the season they already have.
    /// </summary>
    public void SetPlayerSeason(int playerId, string season)
    {
        var index = Players.ToList().FindIndex(p => p.PlayerId == playerId);
        if (index < 0) return;
        var chip = Players[index];
        if (chip.Season == season || !chip.Seasons.Contains(season)) return;
        Players[index] = chip with { Season = season }; // a Replace, which recalculates
    }

    public void RemovePlayer(int playerId)
    {
        var chip = Players.FirstOrDefault(p => p.PlayerId == playerId);
        if (chip != null) Players.Remove(chip);
    }

    /// <summary>
    /// The chip for <paramref name="p"/>, in <paramref name="wanted"/> when that is one of their Regular Season seasons,
    /// otherwise in the newest one with minutes played, otherwise in the newest of their Regular Season seasons,
    /// and only when they have none, in the current season.
    /// </summary>
    private PlayerChip Chip(Player p, IReadOnlyList<PlayerGameRow> games, string? wanted)
    {
        var regular = games.Where(g => g.SeasonType == Regular).ToList();
        var seasons = regular.Select(g => g.Season).Distinct().OrderByDescending(s => s, StringComparer.Ordinal).ToList();
        var season = wanted != null && seasons.Contains(wanted)
            ? wanted
            : regular.Where(g => g.Line.Played).Select(g => g.Season).OrderByDescending(s => s, StringComparer.Ordinal).FirstOrDefault()
              ?? seasons.FirstOrDefault()
              ?? _currentSeason;
        return new PlayerChip(p.PlayerId, p.Name, Seasons.Career(p.FromYear, p.ToYear, _started), season, seasons);
    }

    private ComparedPlayer Read(PivotDb db, Player p)
    {
        var compared = new ComparedPlayer(p.PlayerId, p.Name, p.FromYear, db.GetPlayerGames(p.PlayerId), db.GetPlayerBio(p.PlayerId)?.BirthDate,
            db.GetSeasonGaps(p.PlayerId), !db.HasWholeCareer(p));
        // The teams' abbreviations too, so switching mode or season later needs no database.
        foreach (var team in compared.Games.Select(g => (g.Line.TeamId, g.Season)).Distinct())
            if (!_abbreviations.ContainsKey(team)) _abbreviations[team] = db.GetTeamSeason(team.TeamId, team.Season)?.Abbreviation ?? "";
        return compared;
    }

    private static bool IsDbFailure(Exception ex) => ex is SqliteException or IOException or UnauthorizedAccessException;

    private static string ReadFailure(Exception ex) => $"Couldn't read the database: {ex.Message}";

    /// <summary>Re-reads every player's games and birth date (after a sync), then recalculates.</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            _cache.Clear();
            _ratingsRequested.Clear(); // new results, new ratings
        }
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
            List<string> seasons;
            LeagueAverages league;
            try { (players, seasons, league) = ComparedPlayers(); }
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
                    if (career.PartialCareerPlayerIds.Count > 0) messages.Add(PlayerViewModel.PartialCareerText);
                    if (career.Axis == CareerAxis.SeasonOfCareer)
                        messages.Add(BiosLoading() ? "Loading ages…" : "Ages unavailable — showing season of career");
                    break;
                default:
                    season = Comparisons.ThisSeason(players, seasons, View, ChartStat, league,
                        players.Select((p, i) => RatingsOf(seasons[i])?.GetValueOrDefault(p.PlayerId)).ToList());
                    if (season.GamesPlayed.All(g => g == 0)) messages.Add("No games for these players in the chosen seasons");
                    break;
            }

            Teams = ReadTeams(h2h);
            SeasonData = season;
            H2HData = h2h;
            CareerData = career;
            IsEmpty = false;
            Message = messages.Count == 0 ? null : string.Join(" · ", messages);
        }
    }

    /// <summary>
    /// The current players, each one's chosen season (aligned with the players) and the league averages from memory,
    /// reading from SQLite only what isn't loaded yet. Throws on database failure.
    /// </summary>
    private (List<ComparedPlayer> Players, List<string> Seasons, LeagueAverages League) ComparedPlayers()
    {
        var ids = Players.Select(p => p.PlayerId).ToHashSet();
        foreach (var gone in _cache.Keys.Where(id => !ids.Contains(id)).ToList()) _cache.Remove(gone);

        var missing = Players.Where(p => !_cache.ContainsKey(p.PlayerId)).ToList();
        // Never waits for the league figures: the last known ones (or none) now, and a recalculation when fresh ones arrive.
        if (!_leagues.TryGet(out var league))
        {
            league = LeagueAverages.Empty;
            RequestLeague();
        }
        if (missing.Count > 0)
        {
            using var db = _openDb();
            foreach (var chip in missing)
            {
                var p = db.GetPlayer(chip.PlayerId);
                _cache[chip.PlayerId] = p == null ? null : Read(db, p);
            }
        }
        var present = Players.Where(c => _cache[c.PlayerId] != null).ToList();
        return (present.Select(c => _cache[c.PlayerId]!).ToList(), present.Select(c => c.Season).ToList(), league);
    }

    private IReadOnlyList<PlayerTeam> ReadTeams(HeadToHeadResult? h2h)
    {
        return Players.Select((chip, i) =>
        {
            var games = _cache.GetValueOrDefault(chip.PlayerId)?.Games ?? [];
            IEnumerable<PlayerGameRow> shown = Mode switch
            {
                "HeadToHead" when h2h is { Games.Count: > 0 } => games.Where(g => g.Line.GameId == h2h.Games[^1].GameId),
                "Season" => games.Where(g => g.Season == chip.Season),
                _ => games,
            };
            // Traded within the season: the team they played most games for, and the later one of two equals.
            if (shown.GroupBy(g => g.Line.TeamId).OrderByDescending(t => t.Count()).ThenByDescending(t => t.Max(g => g.Date)).FirstOrDefault() is not { } team)
                return new PlayerTeam(0, chip.Season, "");
            var season = team.MaxBy(g => g.Date)!.Season;
            return new PlayerTeam(team.Key, season, _abbreviations.GetValueOrDefault((team.Key, season), ""));
        }).ToList();
    }

    /// <summary>The season's usage and ratings from memory, or null while they are being read, or fetched from NBA.com.</summary>
    private IReadOnlyDictionary<int, PlayerRatings>? RatingsOf(string season)
    {
        if (_feeds is not null && SeasonFeedService.Has(SeasonFeed.Ratings, season) && _ratingsRequested.Add(season)) _ = Task.Run(async () =>
        {
            try
            {
                Read();
                if (await _feeds.EnsureAsync(SeasonFeed.Ratings, season, Regular).ConfigureAwait(false)) Read();
            }
            catch (Exception) { /* the other rows stand without them */ }
            void Read()
            {
                IReadOnlyDictionary<int, PlayerRatings> read;
                using (var db = _openDb()) read = db.GetRatings(season, Regular);
                lock (_gate)
                {
                    if (read.Count == 0 || _ratings.TryGetValue(season, out var had) && had.Count == read.Count && had.All(x => read.TryGetValue(x.Key, out var now) && now == x.Value)) return;
                    _ratings[season] = read;
                }
                _dispatch(Recalculate);
            }
        });
        return _ratings.GetValueOrDefault(season);
    }

    private bool _leagueRequested;

    /// <summary>Computes the league averages off the calling thread, then recalculates with them. One request at a time.</summary>
    private void RequestLeague()
    {
        if (_leagueRequested) return;
        _leagueRequested = true;
        _ = Task.Run(async () =>
        {
            try { await _leagues.GetAsync(_openDb).ConfigureAwait(false); }
            catch (Exception) { /* rTS% stays blank; the next recalculation asks again */ }
            finally { lock (_gate) _leagueRequested = false; }
            if (_leagues.TryGet(out _)) _dispatch(Recalculate);
        });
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

    /// <summary>Saves the players, each one's season and the mode. Returns the new id, or 0 when there are no players or the database fails (see <see cref="Message"/>).</summary>
    public long Save(string? name)
    {
        if (Players.Count == 0) return 0;
        var finalName = string.IsNullOrWhiteSpace(name)
            ? string.Join(" vs ", Players.Select(p => LastName(p.Name)))
            : name.Trim();
        try
        {
            using var db = _openDb();
            return db.SaveComparison(finalName, Players.Select(p => p.PlayerId).ToList(), Players.Select(p => p.Season).ToList(),
                Mode, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (IsDbFailure(ex))
        {
            Message = $"Couldn't save: {ex.Message}";
            return 0;
        }
    }

    /// <summary>
    /// Replaces the players, their seasons and the mode with a saved comparison, re-reading their games and recalculating once.
    /// A stored season the player has no Regular Season games in (or none stored) gives that player's default season.
    /// On a database failure the current comparison stays and <see cref="Message"/> says why.
    /// </summary>
    public void Load(SavedComparison saved)
    {
        var chips = new List<PlayerChip>();
        var read = new Dictionary<int, ComparedPlayer?>();
        try
        {
            using var db = _openDb();
            for (var i = 0; i < saved.PlayerIds.Count; i++)
            {
                var id = saved.PlayerIds[i];
                if (chips.Count >= MaxPlayers || chips.Any(c => c.PlayerId == id)) continue;
                if (db.GetPlayer(id) is not { } p) continue;
                var compared = Read(db, p);
                read[id] = compared;
                chips.Add(Chip(p, compared.Games, i < saved.Seasons.Count ? saved.Seasons[i] : null));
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

        lock (_gate)
        {
            _cache.Clear();
            foreach (var (id, compared) in read) _cache[id] = compared;
        }
        try { using var db = _openDb(); db.SetSetting(ModeSetting, Mode); }
        catch (Exception) { /* remembering the mode is best effort */ }
        if (Mode == "Career") StartBioLoad();
        Recalculate();
    }
}
