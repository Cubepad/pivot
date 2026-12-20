using CommunityToolkit.Mvvm.ComponentModel;
using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.ViewModels;

public record TeamListItem(int TeamId, string Name, string Abbr, string RecordText);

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

    public void Load()
    {
        var version = ++_loadVersion;
        var today = _today();
        Loading = true;
        LastLoad = Task.Run(() =>
        {
            (string Season, IReadOnlyList<TeamGroup> Groups)? data = null;
            try
            {
                using var db = _openDb();
                data = Build(db, today);
            }
            catch (Exception) { /* shown as a message below */ }
            try
            {
                _dispatch(() =>
                {
                    if (version != _loadVersion) return;
                    Loading = false;
                    if (data is not { } d) { Message = FailedMessage; return; }
                    Season = d.Season;
                    Groups = d.Groups;
                    Message = d.Groups.Count == 0 ? EmptyMessage : null;
                });
            }
            catch (Exception) { /* a dispatcher that is shutting down must not leave an unobserved exception */ }
        });
    }

    private static (string, IReadOnlyList<TeamGroup>) Build(PivotDb db, DateOnly today)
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
        var standings = db.GetStandings(season).GroupBy(s => s.TeamId).ToDictionary(g => g.Key, g => g.First());

        TeamListItem Item(TeamSeason t)
        {
            var r = records.GetValueOrDefault(t.TeamId);
            return new TeamListItem(t.TeamId, $"{t.City} {t.Name}", t.Abbreviation, $"{r?.Wins ?? 0}-{r?.Losses ?? 0}");
        }

        string? ConferenceOf(TeamSeason t) =>
            standings.TryGetValue(t.TeamId, out var s) ? TeamStatText.Conference(s.Conference) : null;

        var groups = new List<TeamGroup>();
        foreach (var conf in new[] { "East", "West" })
        {
            var members = teams.Where(t => ConferenceOf(t) == conf).OrderBy(t => standings[t.TeamId].ConfRank)
                .ThenBy(t => t.City, StringComparer.Ordinal).Select(Item).ToList();
            if (members.Count > 0) groups.Add(new TeamGroup(conf, members));
        }
        var rest = teams.Where(t => ConferenceOf(t) == null).OrderBy(t => $"{t.City} {t.Name}", StringComparer.Ordinal).Select(Item).ToList();
        if (rest.Count > 0) groups.Add(new TeamGroup("Teams", rest));
        return (season, groups);
    }
}
