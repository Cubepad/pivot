using System.Globalization;
using Pivot.Core.Nba;

namespace Pivot.Core.SeasonFeeds;

/// <summary>NBA.com's tables as Pivot's records. A row without the figures is left out.</summary>
internal static class SeasonFeedMapper
{
    public static IReadOnlyList<PlayerRatings> Ratings(StatsTable t) => t.Rows
        .Where(r => t.Get<double?>(r, "OFF_RATING") is not null && t.Get<double?>(r, "DEF_RATING") is not null && t.Get<double?>(r, "USG_PCT") is not null)
        .Select(r => new PlayerRatings(t.Get<int>(r, "PLAYER_ID"), t.Get<int?>(r, "TEAM_ID") ?? 0, t.Get<int>(r, "GP"), t.Get<double?>(r, "MIN") ?? 0,
            100 * t.Get<double>(r, "USG_PCT"), t.Get<double>(r, "OFF_RATING"), t.Get<double>(r, "DEF_RATING")))
        .Where(r => r.Minutes > 0).ToList();

    public static IReadOnlyList<ClutchLine> Clutch(StatsTable t)
    {
        return t.Rows.Where(r => t.Get<double?>(r, "MIN") is > 0).Select(r =>
        {
            int N(string column) => (int)Math.Round(t.Get<double?>(r, column) ?? 0);
            return new ClutchLine(t.Get<int>(r, "PLAYER_ID"), N("TEAM_ID"), N("GP"), N("W"), t.Get<double>(r, "MIN"), N("PTS"), N("REB"), N("AST"), N("STL"), N("BLK"), N("TOV"),
                N("FGM"), N("FGA"), N("FG3M"), N("FG3A"), N("FTM"), N("FTA"), N("PLUS_MINUS"));
        }).ToList();
    }

    public static IReadOnlyList<Lineup> Lineups(StatsTable t) => t.Rows
        .Where(r => t.Get<double?>(r, "MIN") is > 0 && t.Get<double?>(r, "OFF_RATING") is not null && t.Get<double?>(r, "DEF_RATING") is not null)
        .Select(r => new Lineup(t.Get<int>(r, "TEAM_ID"), Ids(t.Get<string?>(r, "GROUP_ID") ?? ""), t.Get<int>(r, "GP"), t.Get<double>(r, "MIN"),
            t.Get<double>(r, "OFF_RATING"), t.Get<double>(r, "DEF_RATING"))).Where(l => l.Players.Count == 5).ToList();

    /// <summary>"-1629029-1629680-" → the ids in between.</summary>
    internal static IReadOnlyList<int> Ids(string group) =>
        group.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(id => id > 0).ToList();

    /// <summary>Players with both halves: without time on the bench there is nothing to compare.</summary>
    public static IReadOnlyList<OnOffLine> OnOff(StatsTable on, StatsTable off)
    {
        var without = off.Rows.GroupBy(r => off.Get<int>(r, "VS_PLAYER_ID")).ToDictionary(g => g.Key, g => g.First());
        return on.Rows.Where(r => on.Get<double?>(r, "MIN") is > 0 && without.ContainsKey(on.Get<int>(r, "VS_PLAYER_ID"))).Select(r =>
        {
            var id = on.Get<int>(r, "VS_PLAYER_ID");
            var o = without[id];
            return new OnOffLine(on.Get<int>(r, "TEAM_ID"), id, on.Get<double>(r, "MIN"), on.Get<double?>(r, "OFF_RATING") ?? 0, on.Get<double?>(r, "DEF_RATING") ?? 0,
                off.Get<double?>(o, "MIN") ?? 0, off.Get<double?>(o, "OFF_RATING") ?? 0, off.Get<double?>(o, "DEF_RATING") ?? 0);
        }).ToList();
    }
}
