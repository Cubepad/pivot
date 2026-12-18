using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Compare;
using Pivot.Core.Data;
using Pivot.Core.Players;
using Pivot.Core.Stats;

namespace Pivot.Core.ViewModels;

/// <summary>A player picked for comparison. <paramref name="Years"/> reads like "2003–2026".</summary>
public record PlayerChip(int PlayerId, string Name, string Years);

/// <summary>Compares up to 4 players in three modes. Reads SQLite only; bios are fetched on demand in Career mode.</summary>
public partial class CompareViewModel : ObservableObject
{
    public const int MaxPlayers = 4;
    private const string ModeSetting = "compare.mode";

    private readonly Func<PivotDb> _openDb;
    private readonly PlayerBioService _bios;
    private readonly Func<DateOnly> _today;
    private readonly Action<Action> _dispatch;
    private readonly Dictionary<int, Task> _attemptedBios = new();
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
        Recalculate();
        if (value == "Career") StartBioLoad();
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
        Recalculate();
        if (Mode == "Career" && e.Action == NotifyCollectionChangedAction.Add) StartBioLoad();
    }

    /// <summary>False for a duplicate, a fifth player or an id that isn't in <c>players</c>.</summary>
    public bool AddPlayer(int playerId)
    {
        if (Players.Count >= MaxPlayers || Players.Any(p => p.PlayerId == playerId)) return false;
        Player? player;
        using (var db = _openDb()) player = db.GetPlayer(playerId);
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

    /// <summary>Recomputes the active mode's result from SQLite; the other two results are cleared.</summary>
    public void Recalculate()
    {
        if (Players.Count == 0)
        {
            SeasonData = null; H2HData = null; CareerData = null;
            IsEmpty = true;
            Message = "Pick players to compare";
            return;
        }

        List<ComparedPlayer> players = new();
        using (var db = _openDb())
        {
            foreach (var chip in Players)
            {
                var p = db.GetPlayer(chip.PlayerId);
                if (p == null) continue;
                players.Add(new ComparedPlayer(p.PlayerId, p.Name, p.FromYear,
                    db.GetPlayerGames(p.PlayerId), db.GetPlayerBio(p.PlayerId)?.BirthDate));
            }
        }

        var messages = new List<string>();
        SeasonResult? season = null;
        HeadToHeadResult? h2h = null;
        CareerResult? career = null;
        switch (Mode)
        {
            case "HeadToHead":
                h2h = Comparisons.HeadToHead(players, View);
                if (players.Count < 2) messages.Add("Add another player for head-to-head");
                else if (h2h.Games.Count == 0) messages.Add("These players never faced each other");
                break;
            case "Career":
                career = Comparisons.Career(players, View, CareerSeasonType, ChartStat);
                if (career.PartialCareerPlayerIds.Count > 0) messages.Add("Career stats from 1996-97 on");
                if (career.Axis == CareerAxis.SeasonOfCareer) messages.Add("Ages unavailable — showing season of career");
                break;
            default:
                season = Comparisons.ThisSeason(players, Season, View, ChartStat);
                if (season.GamesPlayed.All(g => g == 0)) messages.Add($"No games for these players in {Season}");
                break;
        }

        SeasonData = season;
        H2HData = h2h;
        CareerData = career;
        IsEmpty = false;
        Message = messages.Count == 0 ? null : string.Join(" · ", messages);
    }

    /// <summary>
    /// Fetches the bio of every player not yet tried, waits for all in-flight fetches, and always recalculates through the dispatcher.
    /// Never throws: a failed bio just leaves that player without a birth date.
    /// </summary>
    public async Task LoadBiosAsync()
    {
        var waits = new List<Task>();
        foreach (var chip in Players.ToList())
        {
            if (!_attemptedBios.TryGetValue(chip.PlayerId, out var task))
            {
                task = FetchBioAsync(chip.PlayerId);
                _attemptedBios[chip.PlayerId] = task;
            }
            waits.Add(task);
        }
        await Task.WhenAll(waits);
        _dispatch(Recalculate); // always: awaiting this guarantees the VM reflects the bios
    }

    private async Task FetchBioAsync(int playerId)
    {
        try { await _bios.GetAsync(playerId, CancellationToken.None); }
        catch (Exception) { /* the service never throws for us; stay safe anyway */ }
    }

    private void StartBioLoad() => _ = LoadBiosQuietlyAsync();

    private async Task LoadBiosQuietlyAsync()
    {
        try { await LoadBiosAsync(); }
        catch (Exception) { /* fire-and-forget must never leave an unobserved exception */ }
    }

    /// <summary>Saves the players and mode. Returns the new id, or 0 when there are no players.</summary>
    public long Save(string? name)
    {
        if (Players.Count == 0) return 0;
        var finalName = string.IsNullOrWhiteSpace(name)
            ? string.Join(" vs ", Players.Select(p => p.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? p.Name))
            : name.Trim();
        using var db = _openDb();
        return db.SaveComparison(finalName, Players.Select(p => p.PlayerId).ToList(), Mode, DateTimeOffset.UtcNow);
    }

    /// <summary>Replaces the players and mode with a saved comparison, recalculating once.</summary>
    public void Load(SavedComparison saved)
    {
        _suppress = true;
        try
        {
            Players.Clear();
            using (var db = _openDb())
            {
                foreach (var id in saved.PlayerIds)
                {
                    if (Players.Count >= MaxPlayers || Players.Any(p => p.PlayerId == id)) continue;
                    var p = db.GetPlayer(id);
                    if (p != null) Players.Add(Chip(p));
                }
            }
            if (IsMode(saved.Mode)) Mode = saved.Mode;
        }
        finally { _suppress = false; }

        try { using var db = _openDb(); db.SetSetting(ModeSetting, Mode); }
        catch (Exception) { }
        Recalculate();
        if (Mode == "Career") StartBioLoad();
    }
}
