namespace Pivot.Core.StatSearch;

/// <summary>One piece of how a question was read. <see cref="Without"/> is the query with it taken out, or null when it can't be.</summary>
public sealed record StatChip(string Text, StatQuery? Without);

/// <summary>Shows a query as short pieces of text, so the user can see how the question was read and take pieces out.</summary>
public static class StatChips
{
    public static IReadOnlyList<StatChip> For(StatQuery q, int minGames = 0)
    {
        var chips = new List<StatChip> { new(Listing(q), null) };
        foreach (var p in q.Players) chips.Add(new(p.Name, q with { Players = q.Players.Where(x => x.Id != p.Id).ToList() }));
        if (q.Rookies) chips.Add(new("Rookies", q with { Rookies = false }));
        if (q.Position is { } position) chips.Add(new(position switch { "G" => "Guards", "F" => "Forwards", _ => "Centers" }, q with { Position = null }));
        foreach (var c in q.Conditions)
            chips.Add(new(StatNames.Describe(c) + (q.Show == StatShow.Averages && c.Than is null && !StatNames.IsRate(c.Stat) ? " a game" : ""),
                q with { Conditions = q.Conditions.Where(x => x != c).ToList() }));
        if (q.Clutch) chips.Add(new("In the clutch", q with { Clutch = false }));
        if (q.Part is { } part) chips.Add(new(PartName(part), q with { Part = null }));
        if (q.Team is { } team) chips.Add(new(q.Teams ? team.Name : "For the " + team.Name, q with { Team = null }));
        if (q.Opponent is { } opponent) chips.Add(new("Against the " + opponent.Name, q with { Opponent = null }));
        if (q.Home is { } home) chips.Add(new(home ? "Home games" : "Away games", q with { Home = null }));
        if (q.Won is { } won) chips.Add(new(won ? "In wins" : "In losses", q with { Won = null }));
        if (q.Era != SeasonEra.All)
        {
            if (q.Period != StatPeriod.AllTime) chips.Add(new(q.Period.Label, q with { Period = StatPeriod.AllTime }));
            chips.Add(new($"{Seasons.First(q.Era)} on", q with { Era = SeasonEra.All }));
        }
        else chips.Add(new(q.Period.Label, q.Period == StatPeriod.AllTime ? null : q with { Period = StatPeriod.AllTime }));
        if (q.SeasonType == SeasonTypes.Cup) chips.Add(new("NBA Cup" + q.Round switch { 4 => " finals", 3 => " semifinals", 2 => " quarterfinals", _ => "" }, q with { SeasonType = null, Round = null }));
        else if (q.Round is { } round)
        {
            var name = Playoffs.PlayoffSeries.RoundNames[round - 1];
            if (q.Side is { } side) name = $"{side}ern {(name.StartsWith("Conference", StringComparison.Ordinal) ? "" : "Conference ")}{name}";
            chips.Add(new(name, q with { Round = null, Side = null }));
        }
        else if (q.SeasonType is { } type) chips.Add(new(type == SeasonTypes.Regular ? "Regular season" : type, q with { SeasonType = null }));
        if (q.SeriesGame is { } number) chips.Add(new($"Game {number}", q with { SeriesGame = null }));
        if (q.Stakes is { } stakes) chips.Add(new(stakes switch
        {
            StatStakes.Elimination => "Facing elimination", StatStakes.Closeout => "Could win the series", _ => "Deciding games",
        }, q with { Stakes = null }));
        if (q.FaceOff) chips.Add(new("Against each other", q with { FaceOff = false }));
        if (q.Active) chips.Add(new("Still going", q with { Active = false }));
        if (minGames > 1) chips.Add(new($"At least {q.Units(minGames)}", q with { MinGames = 1 }));
        return chips;
    }

    /// <summary>"4th quarter", "1st half", "Overtime".</summary>
    public static string PartName(StatPart part) => part switch
    {
        StatPart.FirstQuarter => "1st quarter", StatPart.SecondQuarter => "2nd quarter", StatPart.ThirdQuarter => "3rd quarter", StatPart.FourthQuarter => "4th quarter",
        StatPart.FirstHalf => "1st half", StatPart.SecondHalf => "2nd half", StatPart.AnyQuarter => "Single quarters", StatPart.AnyHalf => "Single halves", _ => "Overtime",
    };

    private static string Listing(StatQuery q)
    {
        var who = q.Teams ? "Team" : "Player";
        var units = q.Units(2)[2..];
        var each = q.BySeries ? ", series by series" : q.BySeason ? ", season by season" : "";
        return q.Show switch
        {
            StatShow.Averages => $"{who} averages{each}", StatShow.Totals => $"{who} totals{each}",
            StatShow.Streaks => $"{who} streaks{each}",
            StatShow.Counts => $"Most matching {units}{each}", _ => $"{who} {units}" + (q.Sort != StatNames.Date ? "" : q.Descending ? ", newest first" : ", oldest first"),
        };
    }

    /// <summary>
    /// What a question that reaches back past a stat's first season, or past complete box scores, can't count:
    /// "Performance scores start in 1983-84". Empty when there is nothing to say.
    /// </summary>
    public static string Note(StatQuery q)
    {
        var p = q.Period;
        // The search page says it for named players, whose years decide.
        var first = Seasons.First(q.Era) is { } era ? Seasons.StartYear(era)
            : p.FirstSeason is { } season ? Seasons.StartYear(season) : p.From is { } from ? Seasons.StartYear(Seasons.Current(from)) : Seasons.FirstStartYear;
        // Named players bring their own years, and the table shows them.
        if (first >= Seasons.PlayByPlayStartYear || q.Players.Count > 0) return "";
        if (q.Part is not null) return QuartersStart;
        if (q.Clutch) return "Clutch stats start in 1996-97";
        var stats = q.Conditions.SelectMany(c => c.Than is { } than ? new[] { c.Stat, than } : [c.Stat]).Append(q.Sort)
            .Where(s => s is not (StatNames.Games or StatNames.Date)).Distinct().ToList();
        if (stats.Count == 0) return "";
        var latest = stats.MaxBy(StatNames.FirstYear)!;
        var start = StatNames.FirstYear(latest);
        if (start > first && start > 1951) // rebounds and minutes began so early that the next note says enough
        {
            var name = StatNames.Plural(latest);
            return $"{char.ToUpperInvariant(name[0])}{name[1..]}{(latest == StatNames.Score ? "s start" : name.EndsWith('s') ? " start" : " starts")} in {Seasons.Format(start)}";
        }
        // Season averages and totals have the league's own numbers from 1951-52; single games don't.
        var single = q.Show is StatShow.Games or StatShow.Counts or StatShow.Streaks;
        return single && first < Seasons.BoxScoreStartYear && stats.Any(s => s is not ("PTS" or "FGM" or "FTM" or StatNames.OppPts))
            ? "Some box scores before 1983-84 are incomplete" : "";
    }

    public const string QuartersStart = "Quarters and halves start in 1996-97";

    /// <summary>"31 games by 28 players", "12 players", "1 game".</summary>
    public static string Count(StatQuery q, StatResult r)
    {
        static string N(int n, string word) => $"{n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} {word}{(n == 1 ? "" : "s")}";
        var who = q.Teams ? "team" : "player";
        if (q.Show == StatShow.Streaks) return r.Total == r.Subjects ? N(r.Total, who) : N(r.Total, "streak");
        if (q.Show != StatShow.Games) return q.BySeries ? N(r.Total, "series").Replace("seriess", "series", StringComparison.Ordinal) : q.BySeason ? N(r.Total, "season") : N(r.Total, who);
        return r.Total == 0 || q.Players.Count == 1 || q.Team is not null && q.Teams ? q.Units(r.Total) : $"{q.Units(r.Total)} by {N(r.Subjects, who)}";
    }
}
