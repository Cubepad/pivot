using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Scores;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

public record SavedItem(long Id, string Name, string PlayersText, string Mode, DateTimeOffset CreatedAt)
{
    /// <summary>What a screen reader announces for the row (list items take their name from ToString).</summary>
    public override string ToString() => $"{Name}, {PlayersText}";
}

/// <summary>One player's saved game: the headline numbers, and lines of text for the rest.</summary>
public sealed record SavedPerformance(string GameId, int PlayerId, string Name, int TeamId, string TeamAbbr, string Season,
    int Pts, int Reb, int Ast, string GameText, string DateText, string ShootingText, string OtherText, double? Score = null)
{
    public override string ToString() => $"{Name}: {Pts} points, {Reb} rebounds, {Ast} assists, {PerformanceScore.Spoken(Score)}, {GameText}, {DateText}";
}

/// <summary>What the user kept: favourite teams, games, players' performances and comparisons.</summary>
public partial class SavedViewModel : ObservableObject
{
    private readonly Func<PivotDb> _openDb;

    public ObservableCollection<SavedItem> Items { get; } = new();

    private readonly Func<DateOnly> _today;
    private readonly GameDetailsService? _details;
    private readonly Action<Action> _dispatch;

    /// <summary>The season the favourite teams' records are from.</summary>
    public string Season { get; private set; } = "";

    /// <summary>Favourite teams, in the order they were added.</summary>
    [ObservableProperty] public partial IReadOnlyList<TeamListItem> Teams { get; set; } = [];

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
        using var db = _openDb();
        var items = ReadItems(db);
        var (season, groups) = TeamsViewModel.Build(db, _today());
        var order = FavouriteTeams.Load(db).ToList();
        var games = db.GetSavedGames().Select(db.GetGame).OfType<GameSummary>()
            .Select(g => Dated(GameRows.Build(db, g, TimeZoneInfo.Local, CultureInfo.CurrentCulture, DateTimeOffset.UtcNow))).ToList();
        var performances = db.GetSavedPerformances().Select(p => ReadPerformance(db, p.GameId, p.PlayerId)).OfType<SavedPerformance>().ToList();

        Season = season;
        Teams = groups.SelectMany(g => g.Teams).Where(t => t.IsFavourite).OrderBy(t => order.IndexOf(t.TeamId)).ToList();
        Games = games;
        Performances = performances;
        Items.Clear();
        foreach (var i in items) Items.Add(i);
    }

    /// <summary>Saved games come from any season, so each says its day: "Final · 14 Dec 2026".</summary>
    private static GameListItem Dated(GameListItem g) => g with { Status = $"{g.Status} \u00b7 {g.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}" };

    /// <summary>A fetched flow writes a new status without the day; one that changed nothing keeps the old.</summary>
    private static GameListItem Redated(GameListItem before, GameListItem after) => after.Status == before.Status ? after : Dated(after);

    /// <summary>Null when the game or the player's line in it is no longer in the database.</summary>
    private static SavedPerformance? ReadPerformance(PivotDb db, string gameId, int playerId)
    {
        if (db.GetPlayerGameLine(gameId, playerId) is not { } l || db.GetGame(gameId) is not { } g) return null;
        var home = g.HomeTeamId == l.TeamId;
        var (own, opp) = home ? (g.HomePts, g.AwayPts) : (g.AwayPts, g.HomePts);
        var result = own is { } a && opp is { } b ? $" \u00b7 {(a > b ? "W" : "L")} {a}\u2013{b}" : "";
        var shooting = $"{l.Fgm}/{l.Fga} FG \u00b7 {l.Fg3m}/{l.Fg3a} 3PT \u00b7 {l.Ftm}/{l.Fta} FT";
        var tries = 2 * (l.Fga + 0.44 * l.Fta);
        var other = new List<string>();
        if (tries > 0) other.Add((l.Pts / tries * 100).ToString("0.0", CultureInfo.InvariantCulture) + "% TS");
        if (l.Stl > 0) other.Add($"{l.Stl} STL");
        if (l.Blk > 0) other.Add($"{l.Blk} BLK");
        other.Add(Math.Round(l.Min).ToString("0", CultureInfo.InvariantCulture) + " MIN");
        return new SavedPerformance(gameId, playerId, db.GetPlayer(playerId)?.Name ?? $"Player {playerId}", l.TeamId,
            home ? g.HomeAbbr : g.AwayAbbr, g.Season, l.Pts, l.Reb, l.Ast, $"{(home ? "vs" : "at")} {(home ? g.AwayAbbr : g.HomeAbbr)}{result}",
            g.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture), shooting, string.Join(" \u00b7 ", other), db.GetScore(gameId, playerId));
    }

    /// <summary>Stars or unstars a team, and reads the lists again.</summary>
    public void SetFavourite(int teamId, bool favourite)
    {
        using (var db = _openDb()) FavouriteTeams.Set(db, teamId, favourite);
        Load();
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

    /// <summary>The saved comparisons, newest first, at most <paramref name="limit"/> of them.</summary>
    public static IReadOnlyList<SavedItem> ReadItems(PivotDb db, int limit = int.MaxValue)
    {
        var items = new List<SavedItem>();
        foreach (var s in db.GetSavedComparisons().Take(limit))
        {
            var names = s.PlayerIds.Select(id => db.GetPlayer(id)?.Name).Where(n => n != null);
            items.Add(new SavedItem(s.Id, s.Name, string.Join(", ", names), s.Mode, s.CreatedAt));
        }
        return items;
    }

    public void Delete(long id)
    {
        using (var db = _openDb()) db.DeleteSavedComparison(id);
        Load();
    }
}
