using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Players;
using Pivot.Core.Scores;
using Pivot.Core.Stats;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

/// <summary>One player of a saved comparison, with their averages; null when the comparison isn't about one season or a career.</summary>
public sealed record SavedFace(int PlayerId, string Name, int TeamId, string Season, double? Pts, double? Reb, double? Ast);

public sealed record SavedItem(long Id, string Name, string PlayersText, string Mode, DateTimeOffset CreatedAt, IReadOnlyList<SavedFace>? Faces = null)
{
    /// <summary>By content, so a reload that changed nothing leaves the card alone.</summary>
    public bool Equals(SavedItem? other) => other is not null
        && (Id, Name, PlayersText, Mode, CreatedAt) == (other.Id, other.Name, other.PlayersText, other.Mode, other.CreatedAt)
        && (Faces ?? []).SequenceEqual(other.Faces ?? []);

    public override int GetHashCode() => Id.GetHashCode();

    /// <summary>What a screen reader announces for the row (list items take their name from ToString).</summary>
    public override string ToString() => $"{Name}, {PlayersText}";
}

/// <summary>One player's game: the headline numbers, and lines of text for the rest.</summary>
public sealed record SavedPerformance(string GameId, int PlayerId, string Name, int TeamId, string TeamAbbr, string Season,
    int Pts, int? Reb, int? Ast, string GameText, string DateText, string ShootingText, string OtherText, double? Score = null)
{
    public override string ToString() => $"{Name}: {Pts} points, {(Reb is null ? "" : $"{Reb} rebounds, ")}{(Ast is null ? "" : $"{Ast} assists, ")}{PerformanceScore.Spoken(Score)}, {GameText}, {DateText}";
}

/// <summary>A favourite player with their averages from the last regular season they played in, and the team they ended it with.</summary>
/// <param name="Averages">Null for one who hasn't played a regular season game yet; the team and season are then empty.</param>
public sealed record FavouritePlayer(int PlayerId, string Name, int TeamId, string TeamAbbr, string Season, RosterRow? Averages);

/// <summary>What the user kept: favourite teams and players, games, players' performances and comparisons.</summary>
public partial class SavedViewModel : ObservableObject
{
    private readonly Func<PivotDb> _openDb;

    public ObservableCollection<SavedItem> Items { get; } = new();

    private readonly Func<DateOnly> _today;
    private readonly GameDetailsService? _details;
    private readonly Action<Action> _dispatch;
    private int _loadVersion;

    /// <summary>The season the favourite teams' records are from.</summary>
    public string Season { get; private set; } = "";

    /// <summary>Favourite teams, in the order they were added.</summary>
    [ObservableProperty] public partial IReadOnlyList<TeamListItem> Teams { get; set; } = [];

    /// <summary>Favourite players, in the order they were added.</summary>
    [ObservableProperty] public partial IReadOnlyList<FavouritePlayer> Players { get; set; } = [];

    /// <summary>Saved games, most recently saved first.</summary>
    [ObservableProperty] public partial IReadOnlyList<GameListItem> Games { get; set; } = [];

    /// <summary>Saved performances, most recently saved first.</summary>
    [ObservableProperty] public partial IReadOnlyList<SavedPerformance> Performances { get; set; } = [];

    /// <param name="details">Fetches flows for the game cards' previews; without it <see cref="RequestFlow"/> returns false.</param>
    public SavedViewModel(Func<PivotDb> openDb, Func<DateOnly>? today = null, GameDetailsService? details = null, Action<Action>? dispatch = null)
    {
        _openDb = openDb;
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
        _details = details;
        _dispatch = dispatch ?? (a => a());
    }

    public void Load()
    {
        _loadVersion++;
        Apply(Read());
    }

    /// <summary>The same, with the reading off the calling thread. False when a newer load took over. Database errors propagate.</summary>
    public async Task<bool> LoadAsync()
    {
        var version = ++_loadVersion;
        SavedData data;
        try { data = await Task.Run(Read); }
        catch (Exception) when (version != _loadVersion) { return false; }
        if (version != _loadVersion) return false;
        Apply(data);
        return true;
    }

    private sealed record SavedData(string Season, IReadOnlyList<TeamListItem> Teams, IReadOnlyList<FavouritePlayer> Players,
        IReadOnlyList<GameListItem> Games, IReadOnlyList<SavedPerformance> Performances, IReadOnlyList<SavedItem> Items);

    /// <summary>Touches nothing of the view model, so it can run on any thread.</summary>
    private SavedData Read()
    {
        using var db = _openDb();
        var items = ReadItems(db);
        var (season, groups) = TeamsViewModel.Build(db, _today());
        var order = FavouriteTeams.Load(db).ToList();
        var games = db.GetSavedGames().Select(db.GetGame).OfType<GameSummary>()
            .Select(g => Dated(GameRows.Build(db, g, TimeZoneInfo.Local, CultureInfo.CurrentCulture, DateTimeOffset.UtcNow))).ToList();
        var performances = db.GetSavedPerformances().Select(p => ReadPerformance(db, p.GameId, p.PlayerId)).OfType<SavedPerformance>().ToList();
        var teams = groups.SelectMany(g => g.Teams).Where(t => t.IsFavourite).OrderBy(t => order.IndexOf(t.TeamId)).ToList();
        return new SavedData(season, teams, ReadFavouritePlayers(db), games, performances, items);
    }

    private void Apply(SavedData data)
    {
        Season = data.Season;
        Players = data.Players;
        Teams = data.Teams;
        Games = data.Games;
        Performances = data.Performances;
        Items.Clear();
        foreach (var i in data.Items) Items.Add(i);
    }

    /// <summary>Saved games come from any season, so each says its day: "Final · 14 Dec 2026".</summary>
    private static GameListItem Dated(GameListItem g) => g with { Status = $"{g.Status} \u00b7 {g.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}" };

    /// <summary>A fetched flow writes a new status without the day; one that changed nothing keeps the old.</summary>
    private static GameListItem Redated(GameListItem before, GameListItem after) => after.Status == before.Status ? after : Dated(after);

    private static List<FavouritePlayer> ReadFavouritePlayers(PivotDb db)
    {
        var list = new List<FavouritePlayer>();
        foreach (var id in FavouritePlayers.Load(db))
        {
            if (db.GetPlayer(id) is not { } player) continue;
            if (db.LatestRegularSeason(id) is { } season && db.GetPlayerSeason(id, season) is { } line && db.GetPlayerAverages(id, season) is { TeamId: var team })
                list.Add(new FavouritePlayer(id, player.Name, team, db.GetTeamSeason(team, season)?.Abbreviation ?? "", season, TeamViewModel.RosterOf(line)));
            else list.Add(new FavouritePlayer(id, player.Name, 0, "", "", null));
        }
        return list;
    }

    /// <summary>The latest game of each favourite player who has played on or after a day, in the order the players were added.</summary>
    internal static IReadOnlyList<SavedPerformance> ReadLatestGames(PivotDb db, DateOnly since) =>
        FavouritePlayers.Load(db).Select(id => db.LatestPlayerGameId(id) is { } gameId && db.GetGame(gameId) is { } g && g.Date >= since
            ? ReadPerformance(db, gameId, id) : null).OfType<SavedPerformance>().ToList();

    /// <summary>Null when the game or the player's line in it is no longer in the database.</summary>
    public static SavedPerformance? ReadPerformance(PivotDb db, string gameId, int playerId)
    {
        if (db.GetPlayerGameLine(gameId, playerId) is not { } l || db.GetGame(gameId) is not { } g) return null;
        var home = g.HomeTeamId == l.TeamId;
        var (own, opp) = home ? (g.HomePts, g.AwayPts) : (g.AwayPts, g.HomePts);
        var result = own is { } a && opp is { } b ? $" \u00b7 {(a > b ? "W" : "L")} {a}\u2013{b}" : "";
        // Before 1996-97 the tries may not be known, and before 1979-80 there were no threes.
        static string Shots(int made, int? tried, string kind) => tried is null ? $"{made} {kind}" : $"{made}/{tried} {kind}";
        var shooting = string.Join(" \u00b7 ", new[] { Shots(l.Fgm, l.Fga, "FG"), l.Fg3m is { } threes ? Shots(threes, l.Fg3a, "3PT") : null, Shots(l.Ftm, l.Fta, "FT") }.OfType<string>());
        var other = new List<string>();
        if (StatTotals.Ts(l.Pts, l.Fga, l.Fta) is { } ts) other.Add((ts * 100).ToString("0.0", CultureInfo.InvariantCulture) + "% TS");
        if (l.Stl > 0) other.Add($"{l.Stl} STL");
        if (l.Blk > 0) other.Add($"{l.Blk} BLK");
        if (l.Min is { } min) other.Add(Math.Round(min).ToString("0", CultureInfo.InvariantCulture) + " MIN");
        return new SavedPerformance(gameId, playerId, db.GetPlayer(playerId)?.Name ?? $"Player {playerId}", l.TeamId,
            home ? g.HomeAbbr : g.AwayAbbr, g.Season, l.Pts, l.Reb, l.Ast, $"{(home ? "vs" : "at")} {(home ? g.AwayAbbr : g.HomeAbbr)}{result}",
            g.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture), shooting, string.Join(" \u00b7 ", other), db.GetScore(gameId, playerId));
    }

    /// <summary>Stars or unstars a team, and reads the lists again.</summary>
    public Task<bool> SetFavourite(int teamId, bool favourite)
    {
        using (var db = _openDb()) FavouriteTeams.Set(db, teamId, favourite);
        return LoadAsync();
    }

    /// <summary>Stars or unstars a player, and reads the lists again.</summary>
    public Task<bool> SetFavouritePlayer(int playerId, bool favourite)
    {
        using (var db = _openDb()) FavouritePlayers.Set(db, playerId, favourite);
        return LoadAsync();
    }

    /// <summary>Fetches a saved game's flow for its hover preview; true when the game now has one.</summary>
    public async Task<bool> RequestFlow(string gameId)
    {
        var item = Games.FirstOrDefault(g => g.GameId == gameId);
        if (_details == null || item == null || !GameRows.CanPreview(item)) return false;
        if (item.Sparkline != null) return true;
        var details = await _details.GetAsync(gameId, CancellationToken.None);
        _dispatch(() => Games = Games.Select(g => g.GameId == gameId ? Redated(g, GameRows.WithDetails(g, details)) : g).ToList());
        return details.Flow != null;
    }

    /// <summary>The saved comparisons, newest first.</summary>
    private static List<SavedItem> ReadItems(PivotDb db)
    {
        var items = new List<SavedItem>();
        foreach (var s in db.GetSavedComparisons())
        {
            var faces = s.PlayerIds.Select((id, i) => ReadFace(db, id, s.Mode, i < s.Seasons.Count ? s.Seasons[i] : null)).OfType<SavedFace>().ToList();
            items.Add(new SavedItem(s.Id, s.Name, string.Join(", ", faces.Select(f => f.Name)), s.Mode, s.CreatedAt, faces));
        }
        return items;
    }

    /// <summary>Null when the player is no longer in the database. A season without games falls back to their latest, as Compare does.</summary>
    private static SavedFace? ReadFace(PivotDb db, int playerId, string mode, string? season)
    {
        if (db.GetPlayer(playerId) is not { } player) return null;
        var averages = (mode != "Career" && season != null ? db.GetPlayerAverages(playerId, season) : null)
            ?? (mode == "Career" ? db.GetPlayerAverages(playerId, null) : db.LatestRegularSeason(playerId) is { } latest ? db.GetPlayerAverages(playerId, latest) : null);
        if (averages is not { } a) return new SavedFace(playerId, player.Name, 0, "", null, null, null);
        return mode == "HeadToHead" ? new SavedFace(playerId, player.Name, a.TeamId, a.Season, null, null, null) // season averages would mislead there
            : new SavedFace(playerId, player.Name, a.TeamId, a.Season, a.Pts, a.Reb, a.Ast);
    }

    public Task<bool> Delete(long id)
    {
        using (var db = _openDb()) db.DeleteSavedComparison(id);
        return LoadAsync();
    }
}
