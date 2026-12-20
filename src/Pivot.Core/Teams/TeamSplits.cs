using Pivot.Core.Data;

namespace Pivot.Core.Teams;

public record SplitRow(string Group, string Label, int Wins, int Losses, double? WinPct, double? Pts, double? OppPts, double? Net);

public static class TeamSplits
{
    static readonly string[] MonthNames =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    static double Round(double v, int d) => Math.Round(v, d, MidpointRounding.AwayFromZero);

    static SplitRow Make(string group, string label, IReadOnlyCollection<TeamGameRow> games)
    {
        var w = games.Count(g => g.Pts > g.OppPts);
        var l = games.Count - w;
        if (games.Count == 0) return new SplitRow(group, label, 0, 0, null, null, null, null);
        var pts = games.Average(g => (double)g.Pts!.Value);
        var opp = games.Average(g => (double)g.OppPts!.Value);
        return new SplitRow(group, label, w, l, Round((double)w / games.Count, 3), Round(pts, 1), Round(opp, 1), Round(pts - opp, 1));
    }

    public static IReadOnlyList<SplitRow> Compute(IReadOnlyList<TeamGameRow> teamGames, IReadOnlyList<TeamGameRow> seasonGames)
    {
        var games = TeamStats.FinalRegular(teamGames);

        var wl = new Dictionary<int, (int W, int N)>();
        foreach (var g in TeamStats.FinalRegular(seasonGames))
        {
            var (w, n) = wl.GetValueOrDefault(g.TeamId);
            wl[g.TeamId] = (w + (g.Pts > g.OppPts ? 1 : 0), n + 1);
        }
        bool GoodOpp(TeamGameRow g) => wl.TryGetValue(g.OppTeamId, out var r) && r.N > 0 && r.W * 2 >= r.N;

        var anyDates = teamGames.Select(g => g.Date).ToHashSet();
        bool BackToBack(TeamGameRow g) => anyDates.Contains(g.Date.AddDays(-1));
        bool Close(TeamGameRow g) => Math.Abs(g.Pts!.Value - g.OppPts!.Value) <= 5;

        var rows = new List<SplitRow>
        {
            Make("Location", "Home", games.Where(g => g.IsHome).ToList()),
            Make("Location", "Away", games.Where(g => !g.IsHome).ToList()),
            Make("Opponent", "vs .500 or better", games.Where(GoodOpp).ToList()),
            Make("Opponent", "vs under .500", games.Where(g => !GoodOpp(g)).ToList()),
            Make("Margin", "Close (5 or fewer)", games.Where(Close).ToList()),
            Make("Margin", "Other", games.Where(g => !Close(g)).ToList()),
            Make("Rest", "Back-to-back", games.Where(BackToBack).ToList()),
            Make("Rest", "Rested", games.Where(g => !BackToBack(g)).ToList()),
        };

        foreach (var m in games.GroupBy(g => (g.Date.Year, g.Date.Month)).OrderBy(m => m.Min(g => g.Date)))
            rows.Add(Make("Month", MonthNames[m.Key.Month - 1], m.ToList()));
        return rows;
    }
}
