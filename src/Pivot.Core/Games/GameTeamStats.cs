using System.Globalization;
using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Games;

/// <summary>One stat of a game with both teams' numbers, the away team's first.</summary>
/// <param name="AwayNote">The shots behind a percentage, "41 of 88"; empty for a count.</param>
/// <param name="AwayBar">How long the number's bar is, from 0 to 1.</param>
/// <param name="Better">Who did better in it; null when they are level.</param>
public sealed record GameTeamStat(string Label, string Away, string Home, string AwayNote, string HomeNote, double AwayBar, double HomeBar, GameSide? Better);

/// <summary>How the two teams of a game compare, stat by stat. One that wasn't recorded for both is left out.</summary>
public static class GameTeamStats
{
    public static IReadOnlyList<GameTeamStat> Compare(TeamGameLine away, TeamGameLine home)
    {
        if (away.Fga is null or 0 && home.Fga is null or 0 && away.Pts + home.Pts == 0) return []; // nothing has happened yet
        var rows = new List<GameTeamStat>();
        void Shots(string label, int? awayMade, int? awayTried, int? homeMade, int? homeTried)
        {
            if (awayMade is not { } am || awayTried is not { } at || homeMade is not { } hm || homeTried is not { } ht) return;
            // Compared as they are shown, so that two numbers that look alike are level.
            double? a = at == 0 ? null : Math.Round(100.0 * am / at, 1, MidpointRounding.AwayFromZero), h = ht == 0 ? null : Math.Round(100.0 * hm / ht, 1, MidpointRounding.AwayFromZero);
            rows.Add(new(label, Percent(a), Percent(h), $"{am} of {at}", $"{hm} of {ht}", (a ?? 0) / 100, (h ?? 0) / 100, a is null || h is null ? null : Side(a.Value, h.Value)));
        }
        void Count(string label, int? a, int? h, bool fewer = false)
        {
            if (a is not { } x || h is not { } y) return;
            var most = Math.Max(1, Math.Max(x, y));
            rows.Add(new(label, x.ToString(CultureInfo.InvariantCulture), y.ToString(CultureInfo.InvariantCulture), "", "", (double)x / most, (double)y / most, fewer ? Side(y, x) : Side(x, y)));
        }
        Shots("Field goals", away.Fgm, away.Fga, home.Fgm, home.Fga);
        Shots("Three-pointers", away.Fg3m, away.Fg3a, home.Fg3m, home.Fg3a);
        Shots("Free throws", away.Ftm, away.Fta, home.Ftm, home.Fta);
        Count("Rebounds", away.Reb, home.Reb);
        Count("Offensive rebounds", away.Oreb, home.Oreb);
        Count("Assists", away.Ast, home.Ast);
        Count("Steals", away.Stl, home.Stl);
        Count("Blocks", away.Blk, home.Blk);
        Count("Turnovers", away.Tov, home.Tov, fewer: true);
        Count("Fouls", away.Pf, home.Pf, fewer: true);
        return rows;
    }

    /// <summary>A team's line added up from its players', for a game whose own hasn't come yet. A stat that one of them lacks is null.</summary>
    public static TeamGameLine Sum(string gameId, int teamId, bool isHome, IReadOnlyList<PlayerGameLine> players)
    {
        int? Total(Func<PlayerGameLine, int?> stat) => players.All(p => stat(p) is not null) ? players.Sum(p => stat(p)) : null;
        return new TeamGameLine(gameId, teamId, isHome, false, players.Sum(p => p.Pts), Total(p => p.Reb), Total(p => p.Oreb), Total(p => p.Dreb), Total(p => p.Ast),
            Total(p => p.Stl), Total(p => p.Blk), Total(p => p.Tov), Total(p => p.Pf), players.Sum(p => p.Fgm), Total(p => p.Fga), Total(p => p.Fg3m), Total(p => p.Fg3a),
            players.Sum(p => p.Ftm), Total(p => p.Fta), null);
    }

    private static string Percent(double? value) => value is { } v ? v.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "\u2014";

    private static GameSide? Side(double away, double home) => away == home ? null : away > home ? GameSide.Away : GameSide.Home;
}
