using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.Playoffs;

/// <summary>A team in a bracket. The seed is null when it can't be told.</summary>
public sealed record PlayoffTeam(int TeamId, string Abbr, string Name, int? Seed);

/// <summary>
/// One series, or a place for one that isn't settled yet: either team may be missing. <see cref="Top"/> is the better seed
/// and, in the Finals, the team that hosted the first game.
/// </summary>
/// <param name="Round">0 for the first round to 3 for the NBA Finals.</param>
/// <param name="Conference">"East" or "West"; empty for the Finals.</param>
/// <param name="Slot">The place in the conference's round, top to bottom: winners of slots 0 and 1 meet, and of 2 and 3.</param>
public sealed record PlayoffSeries(string Season, int Round, string Conference, int Slot, PlayoffTeam? Top, PlayoffTeam? Bottom,
    int TopWins, int BottomWins, IReadOnlyList<GameSummary> Games)
{
    public static readonly IReadOnlyList<string> RoundNames = ["First Round", "Conference Semifinals", "Conference Finals", "NBA Finals"];

    /// <summary>What the round was called before 1983-84: "East Division Finals". Null from then on.</summary>
    public string? OldTitle { get; init; }

    /// <summary>Wins needed. The first round was best of five until 2002-03, and series before 1983-84 took what the winner has.</summary>
    public int Needed => OldTitle is not null ? Math.Max(1, Math.Max(TopWins, BottomWins)) : Round == 0 && Seasons.StartYear(Season) < 2002 ? 3 : 4;

    public PlayoffTeam? Winner => TopWins >= Needed ? Top : BottomWins >= Needed ? Bottom : null;

    public PlayoffTeam? Loser => Winner is null ? null : Winner == Top ? Bottom : Top;

    /// <summary>"West First Round", "East Finals", "NBA Finals".</summary>
    public string Title => OldTitle ?? Round switch
    {
        0 => $"{Conference} First Round", 1 => $"{Conference} Semifinals", 2 => $"{Conference} Finals", _ => RoundNames[3],
    };

    /// <summary>"OKC beat IND 4–3", "OKC lead 2–1", "Tied 2–2", "OKC v IND", or "To be decided".</summary>
    public string Summary(bool names = false)
    {
        if (Top is null || Bottom is null) return "To be decided";
        string N(PlayoffTeam t) => names ? t.Name : t.Abbr;
        var (most, least) = (Math.Max(TopWins, BottomWins), Math.Min(TopWins, BottomWins));
        if (Winner is { } w) return $"{N(w)} beat {N(Loser!)} {most}\u2013{least}";
        if (most == 0) return $"{N(Top)} v {N(Bottom)}";
        return most == least ? $"{N(Top)} v {N(Bottom)}, tied {most}\u2013{least}" : $"{N(TopWins > BottomWins ? Top : Bottom)} lead {N(TopWins > BottomWins ? Bottom : Top)} {most}\u2013{least}";
    }
}

/// <summary>
/// A season's playoffs as a bracket of fifteen places. It is worked out from the games alone, because only game ids from
/// 2001-02 on say which series a game belongs to: a series is the games between two teams, and its round is how many
/// opponents they had met by then.
/// </summary>
/// <param name="Projected">No playoff game exists yet: the first round is what today's standings would give.</param>
public sealed record PlayoffBracket(string Season, IReadOnlyList<PlayoffSeries> Series, bool Projected)
{
    // Which slot a pairing takes, by its better seed: 1 v 8 and 4 v 5 lead to one semifinal, 3 v 6 and 2 v 7 to the other.
    private static readonly int[] SlotOfSeed = [0, 3, 2, 1];

    /// <summary>
    /// Second seeds the ranks don't show. Until 2003-04 a conference's two division winners had its top two seeds, so in
    /// these years the winner of one division was placed above a team with the same record or a better one.
    /// </summary>
    private static readonly HashSet<(string Season, int TeamId)> SecondSeeds =
    [
        ("1996-97", 1610612760), // Seattle, above Houston
        ("1998-99", 1610612757), // Portland, above Utah
        ("1998-99", 1610612754), // Indiana, above Orlando
    ];

    public PlayoffSeries Final => Series.First(s => s.Round == 3);

    /// <summary>A season from before the sixteen-team bracket: only the series played have a place.</summary>
    public bool Old => Seasons.StartYear(Season) < 1983;

    /// <summary>What the bracket can't show, for the seasons that had something else.</summary>
    public string? Note { get; init; }

    public PlayoffTeam? Champion => Final.Winner;

    public PlayoffSeries? At(int round, string conference, int slot) =>
        Series.FirstOrDefault(s => s.Round == round && s.Conference == conference && s.Slot == slot);

    /// <summary>Reads a season's bracket: the real one once it has playoff games, otherwise a projection. Null without standings.</summary>
    public static PlayoffBracket? Read(PivotDb db, string season) =>
        Build(season, db.GetPlayoffGames(season), db.GetStandings(season), db.GetTeamsInSeason(season));

    /// <param name="games">The season's playoff games, oldest first, played or not.</param>
    public static PlayoffBracket? Build(string season, IReadOnlyList<GameSummary> games, IReadOnlyList<StandingRow> standings, IReadOnlyList<TeamSeason> teams)
    {
        if (Seasons.StartYear(season) < 1983) return OldPlayoffs.Build(season, games, standings, teams);
        var places = standings.GroupBy(s => s.TeamId).ToDictionary(g => g.Key, g => g.First());
        var named = teams.GroupBy(t => t.TeamId).ToDictionary(g => g.Key, g => g.First());
        string? ConferenceOf(int id) => places.TryGetValue(id, out var s) ? TeamStatText.Conference(s.Conference) : null;

        // ---- The series and their rounds ----
        var opponents = new Dictionary<int, List<int>>();
        var pairs = new List<(int A, int B, List<GameSummary> Games)>(); // A hosted the first game
        void Meet(int a, int b)
        {
            if (!opponents.TryGetValue(a, out var met)) opponents[a] = met = [];
            if (!met.Contains(b)) met.Add(b);
        }
        foreach (var g in games)
        {
            if (ConferenceOf(g.HomeTeamId) is null || ConferenceOf(g.AwayTeamId) is null) continue; // a place not filled yet
            Meet(g.HomeTeamId, g.AwayTeamId);
            Meet(g.AwayTeamId, g.HomeTeamId);
            var known = pairs.FirstOrDefault(p => p.A == g.HomeTeamId && p.B == g.AwayTeamId || p.A == g.AwayTeamId && p.B == g.HomeTeamId);
            if (known.Games is null) pairs.Add((g.HomeTeamId, g.AwayTeamId, [g]));
            else known.Games.Add(g);
        }
        int Round((int A, int B, List<GameSummary>) p) => ConferenceOf(p.A) != ConferenceOf(p.B) ? 3
            : Math.Min(2, Math.Max(opponents[p.A].IndexOf(p.B), opponents[p.B].IndexOf(p.A)));
        var rounds = pairs.Select(p => (Pair: p, Round: Round(p))).ToList();

        var projected = pairs.Count == 0;
        if (projected && standings.Count == 0) return null;

        // ---- Seeds ----
        var seeds = new Dictionary<int, int>();
        var firstRound = new Dictionary<(string Conference, int Slot), (int Top, int Bottom)>();
        foreach (var conference in new[] { "East", "West" })
        {
            var met = projected
                ? Projection(places.Values.Where(s => ConferenceOf(s.TeamId) == conference))
                : rounds.Where(r => r.Round == 0 && ConferenceOf(r.Pair.A) == conference).Select(r => (r.Pair.A, r.Pair.B)).ToList();
            var second = rounds.Where(r => r.Round == 1 && ConferenceOf(r.Pair.A) == conference).Select(r => (r.Pair.A, r.Pair.B)).ToList();
            foreach (var (team, seed) in Seed(season, met, second, id => places[id].ConfRank)) seeds[team] = seed;
            foreach (var (a, b) in met)
                firstRound[(conference, SlotOf(seeds[a]))] = seeds[a] < seeds[b] ? (a, b) : (b, a);
        }

        // ---- The fifteen places ----
        PlayoffTeam? Team(int? id) => id is not { } t ? null : new PlayoffTeam(t,
            named.TryGetValue(t, out var n) ? n.Abbreviation : t.ToString(System.Globalization.CultureInfo.InvariantCulture),
            n is null ? "" : TeamNames.Display(n), seeds.TryGetValue(t, out var seed) ? seed : null);

        PlayoffSeries Place(int round, string conference, int slot, int? top, int? bottom)
        {
            var played = pairs.FirstOrDefault(p => p.A == top && p.B == bottom || p.A == bottom && p.B == top).Games ?? [];
            int Wins(int? team) => played.Count(g => g.HomePts is { } h && g.AwayPts is { } a && (h > a ? g.HomeTeamId : g.AwayTeamId) == team);
            return new PlayoffSeries(season, round, conference, slot, Team(top), Team(bottom), Wins(top), Wins(bottom), played);
        }

        var series = new List<PlayoffSeries>();
        var champions = new Dictionary<string, int?>();
        foreach (var conference in new[] { "West", "East" })
        {
            var round = Enumerable.Range(0, 4).Select(slot =>
                firstRound.TryGetValue((conference, slot), out var p) ? Place(0, conference, slot, p.Top, p.Bottom) : Place(0, conference, slot, null, null)).ToList();
            series.AddRange(round);
            for (var r = 1; r <= 2; r++)
            {
                round = Enumerable.Range(0, round.Count / 2).Select(slot =>
                {
                    var (a, b) = (round[2 * slot].Winner?.TeamId, round[2 * slot + 1].Winner?.TeamId);
                    return a is { } x && b is { } y && seeds[y] < seeds[x] ? Place(r, conference, slot, b, a) : Place(r, conference, slot, a, b);
                }).ToList();
                series.AddRange(round);
            }
            champions[conference] = round[0].Winner?.TeamId;
        }
        var hosts = rounds.Where(r => r.Round == 3).Select(r => (int?)r.Pair.A).FirstOrDefault();
        var (first, other) = hosts is not null && hosts == champions["East"] ? (champions["East"], champions["West"]) : (champions["West"], champions["East"]);
        series.Add(Place(3, "", 0, first, other));
        return new PlayoffBracket(season, series, projected);
    }

    private static int SlotOf(int seed) => SlotOfSeed[Math.Min(seed, 9 - seed) - 1];

    /// <summary>First against eighth, second against seventh and so on, for a conference with eight teams or more.</summary>
    private static List<(int A, int B)> Projection(IEnumerable<StandingRow> conference)
    {
        var order = conference.OrderBy(s => s.ConfRank).ThenByDescending(s => s.WinPct).ThenBy(s => s.TeamId).Select(s => s.TeamId).Take(8).ToList();
        return order.Count < 8 ? [] : Enumerable.Range(0, 4).Select(i => (order[i], order[7 - i])).ToList();
    }

    /// <summary>
    /// The seeds of a conference's first round. The standings' ranks aren't enough: tied teams share one, division winners
    /// were moved up, and the Play-In Tournament changes the last two. But the seeds of each pair add up to nine and the
    /// second round shows which pairs share a half, so this takes the numbering that fits both and strays least from the ranks.
    /// </summary>
    private static Dictionary<int, int> Seed(string season, List<(int A, int B)> met, List<(int A, int B)> second, Func<int, int> rank)
    {
        var best = new Dictionary<int, int>();
        var least = double.PositiveInfinity;
        var seeds = new Dictionary<int, int>();

        // The last two seeds can come from the Play-In Tournament, so a low rank there says less.
        double Cost(int team, int seed) => Math.Abs(seed - rank(team)) * (seed <= 6 ? 3 : 1)
            + (seed != 2 && SecondSeeds.Contains((season, team)) ? 50 : 0);

        void Try(int i, double cost)
        {
            if (cost >= least) return;
            if (i == met.Count)
            {
                cost += 100 * second.Count(p => seeds.TryGetValue(p.A, out var a) && seeds.TryGetValue(p.B, out var b) && SlotOf(a) / 2 != SlotOf(b) / 2);
                if (cost < least) (least, best) = (cost, new Dictionary<int, int>(seeds));
                return;
            }
            var (host, guest) = met[i];
            for (var seed = 1; seed <= 8; seed++)
            {
                if (seeds.Any(s => s.Value == seed)) continue;
                (seeds[host], seeds[guest]) = (seed, 9 - seed);
                Try(i + 1, cost + Cost(host, seed) + Cost(guest, 9 - seed) + (seed > 4 ? 0.5 : 0)); // the better seed usually hosts first
                seeds.Remove(host);
                seeds.Remove(guest);
            }
        }
        Try(0, 0);
        return best;
    }
}
