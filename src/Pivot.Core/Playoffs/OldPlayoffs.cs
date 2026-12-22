using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.Playoffs;

/// <summary>
/// The playoffs of 1946-47 to 1982-83. The format changed nearly every few years: byes, best-of-one to best-of-seven
/// series, division winners meeting in a semifinal. So the bracket is read backwards. The last game is the Finals', and each
/// team in a series came from the last series it had won.
/// </summary>
internal static class OldPlayoffs
{
    /// <summary>The one season that began with a round robin in each division rather than with series.</summary>
    private const string RoundRobin = "1953-54";

    /// <summary>The games between two teams, oldest first.</summary>
    private sealed record Meeting(int A, int B, List<GameSummary> Games)
    {
        public int Wins(int team) => Games.Count(g => (g.HomePts > g.AwayPts ? g.HomeTeamId : g.AwayTeamId) == team);
        public int Winner => Wins(A) > Wins(B) ? A : B;
    }

    public static PlayoffBracket? Build(string season, IReadOnlyList<GameSummary> games, IReadOnlyList<StandingRow> standings, IReadOnlyList<TeamSeason> teams)
    {
        var sides = standings.GroupBy(s => s.TeamId).ToDictionary(g => g.Key, g => TeamStatText.Conference(g.First().Conference) ?? "");
        var named = teams.GroupBy(t => t.TeamId).ToDictionary(g => g.Key, g => g.First());
        string SideOf(int team) => sides.GetValueOrDefault(team, "");

        var meetings = games.Where(g => g.HomePts is not null && g.AwayPts is not null)
            .GroupBy(g => (Math.Min(g.HomeTeamId, g.AwayTeamId), Math.Max(g.HomeTeamId, g.AwayTeamId)))
            .Select(g => new Meeting(g.First().HomeTeamId, g.First().AwayTeamId, g.ToList())).ToList();
        if (season == RoundRobin) meetings = WithoutRoundRobin(meetings, SideOf);
        if (meetings.Count == 0) return null;
        var final = meetings.MaxBy(m => m.Games[^1].Date)!;

        PlayoffTeam Team(int id) => new(id, named.GetValueOrDefault(id)?.Abbreviation ?? id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            named.GetValueOrDefault(id) is { } t ? TeamNames.Display(t) : "", null);

        var series = new List<PlayoffSeries>();
        // later: how many series inside the division (or conference) the winner still had to come.
        void Add(Meeting m, int round, string side, int slot, int later)
        {
            series.Add(new PlayoffSeries(season, round, side, slot, Team(m.A), Team(m.B), m.Wins(m.A), m.Wins(m.B), m.Games) { OldTitle = Title(season, m, round, later, SideOf) });
            if (round == 0) return;
            var inside = SideOf(m.A) == SideOf(m.B) ? later + 1 : 0;
            foreach (var (team, place) in new[] { (m.A, 0), (m.B, 1) })
            {
                var before = meetings.Where(o => o != m && (o.A == team || o.B == team) && o.Winner == team && o.Games[^1].Date < m.Games[^1].Date).MaxBy(o => o.Games[^1].Date);
                if (before is null) continue; // a bye
                // The Finals' two halves are the sides of the bracket.
                var half = round == 3 ? team == West(m, SideOf) ? "West" : "East" : side;
                Add(before, round - 1, half, round == 3 ? 0 : 2 * slot + place, inside);
            }
        }
        Add(final, 3, "", 0, 0);
        return new PlayoffBracket(season, series, false)
        {
            Note = season == RoundRobin ? "The playoffs began with a round robin: the top three teams of each division played each other home and away, and the best two met in the division finals." : null,
        };
    }

    /// <summary>The finalist whose half is on the left: the Western one, or the one that isn't Eastern.</summary>
    private static int West(Meeting final, Func<int, string> side) =>
        side(final.A) == "West" || side(final.B) == "East" && side(final.A) != "East" ? final.A : final.B;

    private static string Title(string season, Meeting m, int round, int later, Func<int, string> side)
    {
        if (round == 3) return PlayoffSeries.RoundNames[3];
        var start = Seasons.StartYear(season);
        // In the first two postseasons the division winners met each other, and the runners-up the other side's.
        if (start < 1948) return round == 2 ? "Semifinals" : "Quarterfinals";
        if (side(m.A) != side(m.B)) return "NBA Semifinals"; // 1949-50 had three division winners
        // The two divisions became conferences in 1970-71.
        var name = side(m.A) + (start < 1970 ? " Division" : "");
        return later switch { 0 => $"{name} Finals", 1 => $"{name} Semifinals", _ => $"{name} First Round" };
    }

    /// <summary>
    /// Leaves the round robin's games out. What a division has after it is a best of three between its last two teams, so
    /// that series is counted back from its last game to its winner's second win.
    /// </summary>
    private static List<Meeting> WithoutRoundRobin(List<Meeting> meetings, Func<int, string> side) => meetings.Where(m => side(m.A) != side(m.B))
        .Concat(meetings.Where(m => side(m.A) == side(m.B)).GroupBy(m => side(m.A)).Select(division =>
        {
            var last = division.MaxBy(m => m.Games[^1].Date)!;
            var winner = (last with { Games = [last.Games[^1]] }).Winner;
            var from = last.Games.Count - 1;
            while (from > 0 && (last with { Games = last.Games[from..] }).Wins(winner) < 2) from--;
            return new Meeting(last.Games[from].HomeTeamId, last.Games[from].AwayTeamId, last.Games[from..]);
        })).ToList();
}
