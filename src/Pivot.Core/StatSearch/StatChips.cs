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
        if (q.Team is { } team) chips.Add(new(q.Teams ? team.Name : "For the " + team.Name, q with { Team = null }));
        if (q.Opponent is { } opponent) chips.Add(new("Against the " + opponent.Name, q with { Opponent = null }));
        if (q.Home is { } home) chips.Add(new(home ? "Home games" : "Away games", q with { Home = null }));
        if (q.Won is { } won) chips.Add(new(won ? "In wins" : "In losses", q with { Won = null }));
        chips.Add(new(q.Period.Label, q.Period == StatPeriod.AllTime ? null : q with { Period = StatPeriod.AllTime }));
        if (q.Round is { } round) chips.Add(new(Playoffs.PlayoffSeries.RoundNames[round - 1] + (round < 4 ? ", 2001-02 on" : ""), q with { Round = null }));
        else if (q.SeasonType is { } type) chips.Add(new(type == SeasonTypes.Regular ? "Regular season" : type, q with { SeasonType = null }));
        if (q.Active) chips.Add(new("Still going", q with { Active = false }));
        if (minGames > 1) chips.Add(new($"At least {minGames} games", q with { MinGames = 1 }));
        return chips;
    }

    private static string Listing(StatQuery q)
    {
        var who = q.Teams ? "Team" : "Player";
        var each = q.BySeason ? ", season by season" : "";
        return q.Show switch
        {
            StatShow.Averages => $"{who} averages{each}", StatShow.Totals => $"{who} totals{each}",
            StatShow.Streaks => $"{who} streaks{each}",
            StatShow.Counts => $"Most matching games{each}", _ => $"{who} games" + (q.Sort != StatNames.Date ? "" : q.Descending ? ", newest first" : ", oldest first"),
        };
    }

    /// <summary>"31 games by 28 players", "12 players", "1 game".</summary>
    public static string Count(StatQuery q, StatResult r)
    {
        static string N(int n, string word) => $"{n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} {word}{(n == 1 ? "" : "s")}";
        var who = q.Teams ? "team" : "player";
        if (q.Show == StatShow.Streaks) return r.Total == r.Subjects ? N(r.Total, who) : N(r.Total, "streak");
        if (q.Show != StatShow.Games) return q.BySeason ? N(r.Total, "season") : N(r.Total, who);
        return r.Total == 0 || q.Players.Count == 1 || q.Team is not null && q.Teams ? N(r.Total, "game") : $"{N(r.Total, "game")} by {N(r.Subjects, who)}";
    }
}
