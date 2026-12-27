using Pivot.Core.ViewModels;

namespace Pivot.Core.Live;

/// <summary>Someone who has just scored.</summary>
/// <param name="Points">What they scored since the last look.</param>
/// <param name="Total">Their points in the game now.</param>
public sealed record Scorer(string Name, int Points, int Total);

/// <summary>What is new about one team since the last look.</summary>
/// <param name="Scored">Its score went up.</param>
/// <param name="By">Who did it, most points first; empty while that isn't known. It can come a look later than the score.</param>
public sealed record TeamNews(bool Scored, IReadOnlyList<Scorer> By)
{
    public static readonly TeamNews None = new(false, []);

    public bool IsNews => Scored || By.Count > 0;

    /// <summary>The two lines that name the scorers, as what was scored and the words after it: "+3" "Jalen Brunson", then "now 27 pts",
    /// or the other scorers when there are more.</summary>
    public IReadOnlyList<(string Plus, string Text)> Lines => By switch
    {
        [] => [],
        [var one] => [($"+{one.Points}", Short(one.Name)), ("", $"now {one.Total} pts")],
        [var one, var two] => [($"+{one.Points}", Short(one.Name)), ($"+{two.Points}", Short(two.Name))],
        _ => [($"+{By[0].Points}", Short(By[0].Name)), ($"+{By.Skip(1).Sum(s => s.Points)}", $"{By.Count - 1} others")],
    };

    /// <summary>"Gilgeous-Alexander": a whole name of that length doesn't fit beside the points.</summary>
    private static string Short(string name) => name.Length > 20 && name.IndexOf(' ') is > 1 and var space ? name[(space + 1)..] : name;
}

/// <summary>Compares each look at a live game with the one before it: which team has scored, and who did it.</summary>
public sealed class ScoreWatch
{
    private readonly Side _away = new(), _home = new();
    private ScoreCard? _card;
    private Dictionary<(int TeamId, string Name), int>? _points;

    /// <param name="teams">The box score so far; empty when there is none.</param>
    public (TeamNews Away, TeamNews Home) Look(ScoreCard card, IReadOnlyList<BoxTeam> teams)
    {
        var rows = teams.SelectMany(t => t.Starters.Concat(t.Bench).Select(r => (t.TeamId, Row: r))).ToList();
        var points = rows.Count == 0 ? null : rows.GroupBy(r => (r.TeamId, r.Row.Name)).ToDictionary(g => g.Key, g => g.Max(r => r.Row.Pts));
        var (before, had) = (_card, _points);
        (_card, _points) = (card, points);
        // The first look at a game, one after it had been out of date, or the first box score: nothing to compare with.
        var known = before is { IsLive: true } && before.GameId == card.GameId;
        if (!known || had is null) { _away.Clear(); _home.Clear(); }
        if (!known) return (TeamNews.None, TeamNews.None);
        var (away, home) = card.Gained(before);
        return (_away.Look(away, By(card.Away.TeamId)), _home.Look(home, By(card.Home.TeamId)));

        List<Scorer> By(int teamId) => had is null || points is null ? []
            : points.Where(p => p.Key.TeamId == teamId && p.Value > had.GetValueOrDefault(p.Key))
                .Select(p => new Scorer(p.Key.Name, p.Value - had.GetValueOrDefault(p.Key), p.Value))
                .OrderByDescending(s => s.Points).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Fits a team's score and its players' points together: ESPN often has the score up to 15 seconds before the scorer, and sometimes
    /// the other way round.
    /// </summary>
    private sealed class Side
    {
        private int _unnamed; // points on the score that no player has yet
        private IReadOnlyList<Scorer> _early = []; // players whose points aren't on the score yet

        public void Clear() => (_unnamed, _early) = (0, []);

        public TeamNews Look(int gained, IReadOnlyList<Scorer> by)
        {
            var scored = gained > 0;
            _unnamed = Math.Max(0, _unnamed + gained);
            if (by.Count == 0 && scored) by = _early;
            if (by.Count == 0) return scored ? new TeamNews(true, []) : TeamNews.None;
            if (_unnamed == 0)
            {
                _early = by; // or points moved from one player to another, and no score follows
                return TeamNews.None;
            }
            (_unnamed, _early) = (Math.Max(0, _unnamed - by.Sum(s => s.Points)), []);
            return new TeamNews(scored, by);
        }
    }
}
