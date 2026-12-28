using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

public record TeamListItem(int TeamId, string Name, string Abbr, string RecordText, bool IsFavourite = false,
    string PlaceText = "", string Streak = "");

public record TeamGroup(string Conference, IReadOnlyList<TeamListItem> Teams);

/// <summary>The Teams screen: every team of the current (or latest synced) season, by conference.</summary>
public partial class TeamsViewModel : ObservableObject
{
    public const string EmptyMessage = "No teams synced yet";
    public const string FailedMessage = "Couldn't load teams";

    private readonly Func<PivotDb> _openDb;
    private readonly Func<DateOnly> _today;
    private readonly Action<Action> _dispatch;
    private int _loadVersion;

    [ObservableProperty] public partial bool Loading { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial string Season { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<TeamGroup> Groups { get; set; } = [];

    /// <summary>The most recent load's background work; lets tests wait for it. Never faults.</summary>
    public Task? LastLoad { get; private set; }

    public TeamsViewModel(Func<PivotDb> openDb, Func<DateOnly> today, Action<Action>? dispatch = null)
    {
        _openDb = openDb;
        _today = today;
        _dispatch = dispatch ?? (a => a());
    }

    /// <summary>Loads on a background thread; the result lands through the dispatcher. For refreshes while the page is showing.</summary>
    public void Load()
    {
        var version = ++_loadVersion;
        var today = _today();
        Loading = true;
        LastLoad = Task.Run(() =>
        {
            var data = Read(today);
            try { _dispatch(() => Apply(version, data)); }
            catch (Exception) { /* a dispatcher that is shutting down must not leave an unobserved exception */ }
        });
    }

    /// <summary>
    /// Loads on the calling thread, so the groups exist when it returns. For navigating to the page: the frame's entrance
    /// transition then animates the finished content instead of a spinner. The read is one season of teams and standings.
    /// </summary>
    public void LoadNow()
    {
        var version = ++_loadVersion;
        Loading = true;
        var data = Read(_today());
        LastLoad = Task.CompletedTask;
        Apply(version, data);
    }

    private (string Season, IReadOnlyList<TeamGroup> Groups)? Read(DateOnly today)
    {
        try
        {
            using var db = _openDb();
            return Build(db, today);
        }
        catch (Exception) { return null; /* shown as a message by Apply */ }
    }

    /// <summary>Stores the change on the calling thread, then swaps <see cref="Groups"/> for a copy with that team's item updated.</summary>
    public void SetFavourite(int teamId, bool favourite)
    {
        using (var db = _openDb()) FavouriteTeams.Set(db, teamId, favourite);
        Groups = Groups.Select(g => g.Teams.Any(t => t.TeamId == teamId)
            ? g with { Teams = g.Teams.Select(t => t.TeamId == teamId ? t with { IsFavourite = favourite } : t).ToList() }
            : g).ToList();
    }

    private void Apply(int version, (string Season, IReadOnlyList<TeamGroup> Groups)? data)
    {
        if (version != _loadVersion) return;
        Loading = false;
        if (data is not { } d) { Message = FailedMessage; return; }
        Season = d.Season;
        Groups = d.Groups;
        Message = d.Groups.Count == 0 ? EmptyMessage : null;
    }

    /// <summary>The season shown and its teams by conference, with records and favourites.</summary>
    internal static (string Season, IReadOnlyList<TeamGroup> Groups) Build(PivotDb db, DateOnly today)
    {
        var season = Seasons.Current(today);
        var teams = db.GetTeamsInSeason(season);
        if (teams.Count == 0 && db.LatestSeasonWithGames() is { } latest)
        {
            season = latest;
            teams = db.GetTeamsInSeason(season);
        }
        if (teams.Count == 0) return (season, []);

        var records = db.GetSeasonTeamGames(season, "Regular Season").GroupBy(g => g.TeamId)
            .ToDictionary(g => g.Key, g => TeamStats.Record(g.ToList()));
        var favourites = FavouriteTeams.Load(db).ToHashSet();
        var standings = db.GetStandings(season).GroupBy(s => s.TeamId).ToDictionary(g => g.Key, g => g.First());

        TeamListItem Item(TeamSeason t)
        {
            var r = records.GetValueOrDefault(t.TeamId);
            return new TeamListItem(t.TeamId, TeamNames.Display(t), t.Abbreviation, WinLoss.Text(r?.Wins ?? 0, r?.Losses ?? 0),
                favourites.Contains(t.TeamId),
                standings.TryGetValue(t.TeamId, out var s) && ConferenceOf(t) is { } conference ? $"{TeamStatText.Ordinal(s.ConfRank)} in the {conference}" : "",
                s?.Streak ?? "");
        }

        string? ConferenceOf(TeamSeason t) =>
            standings.TryGetValue(t.TeamId, out var s) ? TeamStatText.Conference(s.Conference) : null;

        var groups = new List<TeamGroup>();
        foreach (var conf in new[] { "East", "West" })
        {
            var members = teams.Where(t => ConferenceOf(t) == conf).OrderBy(t => standings[t.TeamId].ConfRank)
                .ThenBy(TeamNames.Display, StringComparer.Ordinal).Select(Item).ToList();
            if (members.Count > 0) groups.Add(new TeamGroup(conf, members));
        }
        var rest = teams.Where(t => ConferenceOf(t) == null).OrderBy(TeamNames.Display, StringComparer.Ordinal).Select(Item).ToList();
        if (rest.Count > 0) groups.Add(new TeamGroup("Teams", rest));
        return (season, groups);
    }
}
