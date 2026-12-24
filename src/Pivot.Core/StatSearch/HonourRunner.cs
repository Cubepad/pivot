using System.Globalization;
using Pivot.Core.Awards;
using Pivot.Core.Data;

namespace Pivot.Core.StatSearch;

/// <summary>One row of the answer. The averages are the season's, or the career's for a draft pick; null without games.</summary>
/// <param name="Lead">What the row starts with: "2003-04", "4×" or a draft year.</param>
/// <param name="What">"All-NBA First Team", the years, "Player of the Month ×2 · Nov, Jan" or "Pick 1".</param>
public sealed record HonourRow(int PlayerId, string Player, string Lead, string What, string Team, double? Pts, double? Reb, double? Ast);

public sealed record HonourResult(HonourQuery Query, IReadOnlyList<HonourRow> Rows, int Total, int Checked, int Players)
{
    /// <summary>Everyone's awards aren't in yet, and the question is about everyone.</summary>
    public bool IsPartial => Query.Show != HonourShow.Draft && Query.Players.Count == 0 && Checked < Players;
}

/// <summary>Answers a <see cref="HonourQuery"/> from the database.</summary>
public static class HonourRunner
{
    public const int Limit = 200;

    public static HonourResult Run(PivotDb db, HonourQuery q)
    {
        var (known, players) = db.AwardProgress();
        var where = new List<string>();
        var args = new List<(string, object)>();
        void Add(string sql, string name, object value) { where.Add(sql); args.Add((name, value)); }
        if (q.Players.Count > 0) where.Add($"x.player_id IN ({string.Join(", ", q.Players.Select(p => p.Id))})");
        var drafted = q.Show == HonourShow.Draft;
        var year = drafted ? "x.year" : "x.end_year";
        if (q.FirstYear is { } first) Add($"{year} >= $first", "$first", first);
        if (q.LastYear is { } last) Add($"{year} <= $last", "$last", last);
        if (q.Team is { } team)
        {
            if (drafted) Add("x.team_id = $team", "$team", team.Id);
            else
            {
                // An All-Star selection comes without a team: the player's own that season stands in.
                Add("(fold(x.team) LIKE $team OR x.team = '' AND EXISTS (SELECT 1 FROM player_game_lines l JOIN games g ON g.game_id = l.game_id WHERE l.player_id = x.player_id AND g.season = x.season AND l.team_id = $teamId))",
                    "$team", "%" + PivotDb.Fold(Nickname(team.Name)));
                args.Add(("$teamId", team.Id));
            }
        }
        if (drafted)
        {
            if (q.Round is { } round) Add("x.round = $round", "$round", round);
            if (q.FirstPick is { } from) Add("x.overall >= $from", "$from", from);
            if (q.LastPick is { } to) Add("x.overall <= $to", "$to", to);
            if (q.Origin is { } origin) Add("x.origin = $origin", "$origin", origin);
        }
        else
        {
            if (q.Award is { } award) Add("x.award = $award", "$award", award);
            if (q.TeamNo is { } no) Add("x.team_no = $no", "$no", no);
        }
        var filter = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
        var (rows, total) = q.Show switch { HonourShow.Draft => Drafted(db, filter, args), HonourShow.Counts => Counted(db, q, filter, args), _ => Awarded(db, filter, args) };
        return new HonourResult(q, rows, total, known, players);
    }

    private static string Nickname(string team) => team.EndsWith("Trail Blazers", StringComparison.Ordinal) ? "Trail Blazers" : team[(team.LastIndexOf(' ') + 1)..];

    private static (IReadOnlyList<HonourRow>, int) Awarded(PivotDb db, string filter, List<(string, object)> args)
    {
        var all = db.Query("SELECT x.player_id, x.award, x.season, x.team_no, x.team, x.times, x.dates, p.name FROM player_awards x JOIN players p ON p.player_id = x.player_id" + filter,
            args, r => (Award: PivotDb.ReadAward(r), Name: r.GetString(7)));
        var shown = all.OrderByDescending(x => x.Award.EndYear).ThenBy(x => AwardKinds.Rank(x.Award.Award)).ThenBy(x => x.Award.TeamNo ?? 0).ThenBy(x => x.Name, StringComparer.CurrentCulture).Take(Limit);
        return (shown.Select(x =>
        {
            var a = x.Award;
            var averages = a.Season.Length > 4 ? db.GetPlayerAverages(a.PlayerId, a.Season) : null;
            return Row(a.PlayerId, x.Name, a.Season, AwardKinds.Title(a.Award, a.TeamNo) + (a.Times > 1 ? $" ×{a.Times}" : "") + (a.When is { Length: > 0 } when ? $" \u00b7 {when}" : ""),
                a.Team.Length > 0 || averages is null ? a.Team : db.GetTeamSeason(averages.TeamId, a.Season) is { } t ? Teams.TeamNames.Display(t) : "", averages);
        }).ToList(), all.Count);
    }

    private static (IReadOnlyList<HonourRow>, int) Counted(PivotDb db, HonourQuery q, string filter, List<(string, object)> args)
    {
        var all = db.Query("SELECT x.player_id, x.award, x.season, x.team_no, x.team, x.times, x.dates, p.name FROM player_awards x JOIN players p ON p.player_id = x.player_id" + filter,
                args, r => (Award: PivotDb.ReadAward(r), Name: r.GetString(7)))
            .GroupBy(x => (x.Award.PlayerId, x.Name)).Select(g => (g.Key.PlayerId, g.Key.Name, Times: g.Sum(x => x.Award.Times), Years: g.Select(x => x.Award.EndYear).Distinct().Order().ToList()))
            .Where(x => x.Times >= q.MinTimes).OrderByDescending(x => x.Times).ThenByDescending(x => x.Years[^1]).ThenBy(x => x.Name, StringComparer.CurrentCulture).ToList();
        return (all.Take(Limit).Select(x => Row(x.PlayerId, x.Name, $"{x.Times}\u00d7", Spans(x.Years), "", db.GetPlayerAverages(x.PlayerId, null))).ToList(), all.Count);
    }

    /// <summary>"2009, 2010, 2012–2014".</summary>
    internal static string Spans(IReadOnlyList<int> years)
    {
        var parts = new List<string>();
        for (var i = 0; i < years.Count; i++)
        {
            var start = i;
            while (i + 1 < years.Count && years[i + 1] == years[i] + 1) i++;
            if (i - start >= 2) parts.Add($"{years[start]}\u2013{years[i]}");
            else for (var j = start; j <= i; j++) parts.Add(years[j].ToString(CultureInfo.InvariantCulture));
        }
        return string.Join(", ", parts);
    }

    private static (IReadOnlyList<HonourRow>, int) Drafted(PivotDb db, string filter, List<(string, object)> args)
    {
        var all = db.Query("SELECT player_id, name, year, round, pick, overall, team_id, team, origin FROM draft_picks x" + filter + " ORDER BY year DESC, overall IS NULL, overall, round, pick, name", args, PivotDb.ReadPick);
        return (all.Take(Limit).Select(p =>
        {
            var pick = p.Overall is { } n ? $"Pick {n}" : p.Round is { } round ? $"Round {round}" : "Pick not recorded";
            return Row(p.PlayerId, p.Name, p.Year.ToString(CultureInfo.InvariantCulture), p.Origin.Length > 0 ? $"{pick} \u00b7 {p.Origin}" : pick, p.Team, db.GetPlayerAverages(p.PlayerId, null));
        }).ToList(), all.Count);
    }

    private static HonourRow Row(int id, string name, string lead, string what, string team, PlayerAverages? a) =>
        new(id, name, lead, what, team, a?.Pts, a?.Reb, a?.Ast);

    // ---- Words ----

    /// <summary>How the question was read, a piece at a time.</summary>
    public static IReadOnlyList<StatChip> Chips(HonourQuery q)
    {
        var chips = new List<string>();
        if (q.Show == HonourShow.Draft)
        {
            chips.Add("Draft picks");
            if (q.FirstPick is { } from) chips.Add(from == q.LastPick ? $"Pick {from}" : q.LastPick == 14 ? "Lottery picks" : $"Top {q.LastPick}");
            if (q.Round is { } round) chips.Add($"Round {round}");
            if (q.Origin is { } origin) chips.Add("From " + origin);
        }
        else chips.Add(q.Award is { } award ? AwardKinds.Title(award, q.TeamNo) : "All awards");
        chips.AddRange(q.Players.Select(p => p.Name));
        if (q.Team is { } team) chips.Add(team.Name);
        if (q.MinTimes > 1) chips.Add($"At least {q.MinTimes}");
        chips.Add(q.Period.Length > 0 ? q.Period : "All seasons");
        return chips.Select(c => new StatChip(c, null)).ToList();
    }

    /// <summary>"22 All-Star selections", "61 players", "60 picks".</summary>
    public static string Count(HonourResult r)
    {
        string N(int n, string one, string many) => $"{n.ToString("N0", CultureInfo.CurrentCulture)} {(n == 1 ? one : many)}";
        var q = r.Query;
        if (q.Show == HonourShow.Draft) return N(r.Total, "pick", "picks");
        if (q.Show == HonourShow.Counts) return N(r.Total, "player", "players");
        if (q.Award is not { } award || AwardKinds.Get(award).Often) return N(r.Total, "award", "awards");
        var kind = AwardKinds.Get(award);
        return q.Players.Count > 0 ? N(r.Total, kind.Plural.TrimEnd('s'), kind.Plural) : N(r.Total, "winner", "winners");
    }
}
