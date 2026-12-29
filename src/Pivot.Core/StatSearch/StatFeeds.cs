using System.Text.RegularExpressions;
using Pivot.Core.Data;
using Pivot.Core.SeasonFeeds;

namespace Pivot.Core.StatSearch;

/// <summary>
/// Questions NBA.com's season figures answer rather than box scores: clutch stats, usage and the ratings. They are a player's for
/// a whole season, so a question about them lists averages or totals and can't be about some of the games.
/// </summary>
internal static class StatFeeds
{
    public const string WholeSeasons = "Clutch stats, usage and ratings cover whole seasons, not some of the games.";
    public const string PlayersOnly = "Clutch stats, usage and ratings are for players, not teams.";
    /// <summary>Fewest minutes a game for a list of ratings: a few minutes with the starters make anyone look good.</summary>
    public const int LeastMinutes = 15;

    private static readonly string[] ClutchColumns = ["PTS", "REB", "AST", "PLUS_MINUS", "FG%", "3P%", "FT%", "TS%", "MIN"];
    private static readonly string[] RatingColumns = [StatNames.Usage, StatNames.OffRating, StatNames.DefRating, StatNames.NetRating, StatNames.Score, "MIN", "PTS", "TS%"];

    private static readonly Regex Clutch = new(
        @"\b(?:(?:in|during|over|of|for) )?(?:the )?(?:(?:last|final) (?:five|5) minutes?(?: of (?:a )?(?:(?:close|tight|clutch) )*games?)?|(?:clutch|crunch)(?:[- ]?time)?(?: (?:situations?|moments?|minutes))?)\b",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex Clutchest = new(@"\b(?:(most) clutch|clutchest)\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Takes "in the clutch" out of a question; "the most clutch players" are the best ones in it.</summary>
    public static bool TakeClutch(ref string text)
    {
        // "Most clutch points" still means the most points.
        var whole = text;
        var t = Clutchest.Replace(whole, m => m.Groups[1].Success && Regex.IsMatch(whole[(m.Index + m.Length)..], @"^ (?!players?\b|guys?\b|performers?\b|rookies?\b|guards?\b|forwards?\b|cent(?:er|re)s?\b)\S") ? " most ~clutch~ " : " best ~clutch~ ");
        t = t.Replace("~clutch~", "clutch", StringComparison.Ordinal);
        if (!Clutch.IsMatch(t)) return false;
        text = Regex.Replace(Clutch.Replace(t, " "), @"\s+", " ").Trim();
        return true;
    }

    /// <summary>What the question needs from NBA.com, or null when box scores have it all.</summary>
    public static SeasonFeed? Of(StatQuery q) => q.Clutch ? SeasonFeed.Clutch
        : StatNames.IsRating(q.Sort) || q.Conditions.Any(c => StatNames.IsRating(c.Stat) || c.Than is { } than && StatNames.IsRating(than)) ? SeasonFeed.Ratings : null;

    /// <summary>The seasons in question that NBA.com has figures for, newest first.</summary>
    public static IReadOnlyList<string> SeasonsOf(PivotDb db, StatQuery q)
    {
        var p = q.Period;
        var era = Seasons.First(q.Era);
        return db.GetFinishedSeasons(q.SeasonType ?? SeasonTypes.Regular)
            .Where(s => SeasonFeedService.Has(SeasonFeed.Ratings, s) && (p.FirstSeason is null || string.CompareOrdinal(s, p.FirstSeason) >= 0) && (p.LastSeason is null || string.CompareOrdinal(s, p.LastSeason) <= 0)
                && (p.Only is null || p.Only.Split(',').Contains(s)) && (era is null || string.CompareOrdinal(s, era) >= 0)
                && (q.Players.Count == 0 || q.Players.Any(x => db.PlayedInSeason(x.Id, s)))).OrderDescending(StringComparer.Ordinal).ToList();
    }

    /// <summary>Makes the question one the season figures can answer, and says what had to go.</summary>
    /// <param name="current">The season meant when it names a day or a week.</param>
    public static StatQuery Fit(StatQuery q, bool listed, StatPeriod current, List<string> gone, List<string> why)
    {
        if (Of(q) is not { } feed) return q;
        void Drop(string what)
        {
            gone.Add(what);
            why.Add(WholeSeasons);
        }
        if (q.Opponent is { } opponent) Drop("against the " + opponent.Name);
        if (q.Home is { } home) Drop(home ? "at home" : "away");
        if (q.Won is { } won) Drop(won ? "in wins" : "in losses");
        if (q.Part is { } part) Drop(StatChips.PartName(part).ToLowerInvariant());
        if (q.Round is not null || q.SeriesGame is not null || q.Stakes is not null) Drop("some playoff games");
        if (q.Period is { From: not null } or { LastGames: not null }) Drop(q.Period.Label.ToLowerInvariant());
        if (q.Teams && q.Team is null)
        {
            gone.Add("teams");
            why.Add(PlayersOnly);
        }
        var period = q.Period is { From: not null } or { LastGames: not null } ? current : q.Period;
        if (feed == SeasonFeed.Ratings && q.Conditions.Any(c => c.Stat == StatNames.Doubles)) Drop("double-doubles");
        var totals = feed == SeasonFeed.Clutch && (q.Show == StatShow.Totals || !listed && q.Show == StatShow.Games && q.Conditions.Count == 0) && !StatNames.IsRate(q.Sort);
        var sort = feed == SeasonFeed.Clutch && (StatNames.IsRating(q.Sort) || q.Sort is StatNames.Score or StatNames.OppPts or StatNames.Doubles) ? "PTS" : q.Sort;
        if (sort == StatNames.Games && feed == SeasonFeed.Ratings) sort = q.Conditions.First(c => StatNames.IsRating(c.Stat)).Stat;
        return q with
        {
            Teams = false, Opponent = null, Home = null, Won = null, Part = null, Round = null, Side = null, SeriesGame = null, Stakes = null, FaceOff = false, BySeries = false, Active = false,
            Show = totals ? StatShow.Totals : StatShow.Averages, Period = period, SeasonType = q.SeasonType is SeasonTypes.Playoffs ? SeasonTypes.Playoffs : SeasonTypes.Regular,
            // A rating of several seasons together doesn't exist, so they are listed one by one.
            BySeason = q.BySeason || feed == SeasonFeed.Ratings && !(period.FirstSeason is { } first && first == period.LastSeason),
            Conditions = q.Conditions.Where(c => feed == SeasonFeed.Clutch ? ClutchColumns.Contains(c.Stat) || Counted(c.Stat) : c.Stat != StatNames.Doubles).ToList(), Sort = sort,
        };
    }

    /// <summary>A changed question that now spans seasons: a rating is listed for each.</summary>
    public static StatQuery Changed(StatQuery q) => Of(q) == SeasonFeed.Ratings && !(q.Period.FirstSeason is { } first && first == q.Period.LastSeason) ? q with { BySeason = true } : q;

    private static bool Counted(string stat) => stat is "STL" or "BLK" or "TOV" or "FGM" or "FGA" or "FG3M" or "FG3A" or "FTM" or "FTA" or StatNames.Games or "EFG%" or "AST/TO";

    public static StatResult Run(PivotDb db, StatQuery q)
    {
        var feed = Of(q)!.Value;
        var type = q.SeasonType ?? SeasonTypes.Regular;
        // Who counts, their team and their other averages come from the box scores, season by season.
        var plain = q with { Clutch = false, Show = StatShow.Averages, BySeason = true, Sort = "MIN", Descending = true, Conditions = [], Limit = int.MaxValue, SeasonType = type, MinGames = 1, Brief = false };
        IReadOnlyList<StatRow> rows = StatQueryRunner.Run(db, plain).Rows;
        var asked = q.Conditions.SelectMany(c => c.Than is { } than ? new[] { c.Stat, than } : [c.Stat]).Append(q.Sort).Where(s => s is not (StatNames.Games or StatNames.Date)).Distinct().ToList();
        var usual = feed == SeasonFeed.Clutch ? ClutchColumns : RatingColumns;
        IReadOnlyList<string> columns = q.Brief ? [q.Sort] : [.. usual, .. asked.Where(s => !usual.Contains(s))];
        if (feed == SeasonFeed.Ratings)
        {
            var ratings = rows.Select(r => r.Season).Distinct().ToDictionary(s => s, s => db.GetRatings(s, type));
            rows = rows.Where(r => ratings[r.Season].ContainsKey(r.PlayerId)).Select(r =>
            {
                var own = ratings[r.Season][r.PlayerId];
                return r with
                {
                    Values = new Dictionary<string, double?>(r.Values)
                    {
                        [StatNames.Usage] = own.Usage / 100, [StatNames.OffRating] = own.Off, [StatNames.DefRating] = own.Def, [StatNames.NetRating] = own.Net,
                    },
                };
            }).ToList();
        }
        else
        {
            var lines = rows.Select(r => r.Season).Distinct().ToDictionary(s => s, s => db.GetClutch(s, type));
            var totals = q.Show == StatShow.Totals;
            rows = rows.Where(r => lines[r.Season].ContainsKey(r.PlayerId)).GroupBy(r => (r.PlayerId, q.BySeason ? r.Season : "")).Select(g =>
            {
                var latest = g.MaxBy(r => r.Season, StringComparer.Ordinal)!;
                var sum = g.Select(r => lines[r.Season][r.PlayerId]).Aggregate(Add);
                return latest with { Games = sum.Games, Values = Values(sum, totals) };
            }).ToList();
        }
        var least = q.MinGames ?? (q.Players.Count > 0 || q.Show == StatShow.Totals || rows.Count == 0 ? 1 : Math.Max(1, (int)Math.Ceiling(rows.Max(r => r.Games) * Math.Max(q.MinGamesShare, q.BySeason ? 0.5 : 0.25))));
        return StatQueryRunner.Rank(q, rows.Where(r => r.Games >= least && q.Conditions.All(c => StatQueryRunner.Holds(c, r.Values))), columns, least);
    }

    internal static ClutchLine Add(ClutchLine a, ClutchLine b) => new(a.PlayerId, a.TeamId, a.Games + b.Games, a.Wins + b.Wins, a.Minutes + b.Minutes, a.Pts + b.Pts, a.Reb + b.Reb, a.Ast + b.Ast,
        a.Stl + b.Stl, a.Blk + b.Blk, a.Tov + b.Tov, a.Fgm + b.Fgm, a.Fga + b.Fga, a.Fg3m + b.Fg3m, a.Fg3a + b.Fg3a, a.Ftm + b.Ftm, a.Fta + b.Fta, a.PlusMinus + b.PlusMinus);

    private static Dictionary<string, double?> Values(ClutchLine c, bool totals)
    {
        double? Of(double total) => totals ? total : c.Games > 0 ? total / c.Games : null;
        return new()
        {
            ["PTS"] = Of(c.Pts), ["REB"] = Of(c.Reb), ["AST"] = Of(c.Ast), ["STL"] = Of(c.Stl), ["BLK"] = Of(c.Blk), ["TOV"] = Of(c.Tov), ["MIN"] = Of(c.Minutes), ["PLUS_MINUS"] = Of(c.PlusMinus),
            ["FGM"] = Of(c.Fgm), ["FGA"] = Of(c.Fga), ["FG3M"] = Of(c.Fg3m), ["FG3A"] = Of(c.Fg3a), ["FTM"] = Of(c.Ftm), ["FTA"] = Of(c.Fta), [StatNames.Games] = c.Games,
            ["FG%"] = c.FgPct, ["3P%"] = c.Fg3Pct, ["FT%"] = c.FtPct, ["TS%"] = c.TsPct, ["EFG%"] = c.Fga > 0 ? (c.Fgm + 0.5 * c.Fg3m) / c.Fga : null, ["AST/TO"] = c.Tov > 0 ? (double)c.Ast / c.Tov : null,
        };
    }
}
