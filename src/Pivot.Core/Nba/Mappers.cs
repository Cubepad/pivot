using System.Globalization;
using System.Text.Json;
using Pivot.Core.Awards;
using Pivot.Core.Shots;
using Pivot.Core.Data;
using Pivot.Core.Stats;
using Pivot.Core.Teams;

namespace Pivot.Core.Nba;

/// <summary>Turns NBA.com result tables into Pivot records.</summary>
public static class Mappers
{
    /// <summary>
    /// Games on a neutral court: both teams' rows read "A @ B", so the log doesn't say which one is the home team.
    /// </summary>
    public static IReadOnlyList<string> NeutralGames(StatsTable t) =>
        t.Rows.GroupBy(r => t.Get<string>(r, "GAME_ID"))
            .Where(g => g.Count() == 2 && g.All(r => IsAway(t, r)))
            .Select(g => g.Key).ToList();

    private static bool IsAway(StatsTable t, JsonElement[] row) =>
        (t.Get<string?>(row, "MATCHUP") ?? "").Contains(" @ ", StringComparison.Ordinal);

    /// <param name="homeTeams">The home team by game id, for <see cref="NeutralGames"/>. One that isn't listed takes the
    /// second row's team: a game with its sides guessed beats a missing game.</param>
    public static (IReadOnlyList<Game> Games, IReadOnlyList<TeamGameLine> Lines, IReadOnlyList<TeamSeason> Teams)
        FromTeamGameLog(StatsTable t, string season, string seasonType, IReadOnlyDictionary<string, int>? homeTeams = null)
    {
        var games = new List<Game>();
        var lines = new List<TeamGameLine>();
        var teams = new Dictionary<int, TeamSeason>();
        var old = !Seasons.HasPlayByPlay(season);
        int? N(JsonElement[] row, string col) => old ? t.Get<int?>(row, col) : I(t, row, col);

        foreach (var group in t.Rows.GroupBy(r => t.Get<string>(r, "GAME_ID")))
        {
            JsonElement[]? home = null, away = null;
            foreach (var row in group)
            {
                var matchup = t.Get<string?>(row, "MATCHUP") ?? "";
                if (matchup.Contains(" vs. ", StringComparison.Ordinal)) home ??= row;
                else if (IsAway(t, row)) away ??= row;
            }
            if (home == null && group.Count() == 2 && group.All(r => IsAway(t, r)))
            {
                var rows = group.ToArray();
                var first = homeTeams != null && homeTeams.TryGetValue(group.Key, out var id) && t.Get<int>(rows[0], "TEAM_ID") == id;
                (home, away) = first ? (rows[0], rows[1]) : (rows[1], rows[0]);
            }
            if (home == null || away == null) continue; // incomplete game: skip it entirely
            if (InProgress(t, home) && InProgress(t, away)) continue;

            var gameId = group.Key;
            var homeId = t.Get<int>(home, "TEAM_ID");
            var awayId = t.Get<int>(away, "TEAM_ID");
            games.Add(new Game(gameId, season, seasonType, ParseDate(t.Get<string>(home, "GAME_DATE")),
                homeId, awayId, t.Get<int?>(home, "PTS"), t.Get<int?>(away, "PTS")));

            foreach (var (row, isHome) in new[] { (home, true), (away, false) })
            {
                var teamId = t.Get<int>(row, "TEAM_ID");
                lines.Add(new TeamGameLine(gameId, teamId, isHome, t.Get<string?>(row, "WL") == "W",
                    I(t, row, "PTS"), N(row, "REB"), N(row, "OREB"), N(row, "DREB"), N(row, "AST"),
                    N(row, "STL"), N(row, "BLK"), N(row, "TOV"), N(row, "PF"), I(t, row, "FGM"),
                    N(row, "FGA"), N(row, "FG3M"), N(row, "FG3A"), I(t, row, "FTM"), N(row, "FTA"),
                    N(row, "PLUS_MINUS")));
                teams.TryAdd(teamId, new TeamSeason(teamId, season, "",
                    t.Get<string?>(row, "TEAM_NAME") ?? "", Abbreviation(t.Get<string?>(row, "TEAM_ABBREVIATION") ?? "", season)));
            }
        }
        return (games, lines, teams.Values.ToList());
    }

    /// <summary>
    /// The logs list a game from its tip-off, with the stats so far and no winner. Those aren't results yet: the game stays
    /// "Live" from the schedule, and out of averages, until a later sync finds it finished.
    /// </summary>
    private static bool InProgress(StatsTable t, JsonElement[] row) =>
        t.Headers.Contains("WL") && string.IsNullOrEmpty(t.Get<string?>(row, "WL"));

    /// <summary>
    /// Until 1995-96 NBA.com has four teams under other letters than from 1996-97 on. The 76ers, Spurs, Warriors and Jazz
    /// go by today's.
    /// </summary>
    internal static string Abbreviation(string abbreviation, string season) => Seasons.HasPlayByPlay(season) ? abbreviation : abbreviation switch
    {
        "PHL" => "PHI", "SAN" => "SAS", "GOS" => "GSW", "UTH" => "UTA", _ => abbreviation,
    };

    /// <param name="season">
    /// Before 1996-97 a stat without a number is one nobody recorded, and stays missing. From then on NBA.com has every stat
    /// and leaves out only the odd zero.
    /// </param>
    public static IReadOnlyList<PlayerGameLine> FromPlayerGameLog(StatsTable t, string season)
    {
        var old = !Seasons.HasPlayByPlay(season);
        int? N(JsonElement[] row, string col) => old ? t.Get<int?>(row, col) : I(t, row, col);
        var result = new List<PlayerGameLine>();
        foreach (var r in t.Rows)
        {
            if (InProgress(t, r)) continue;
            result.Add(new PlayerGameLine(t.Get<string>(r, "GAME_ID"), t.Get<int>(r, "PLAYER_ID"), t.Get<int>(r, "TEAM_ID"),
                ParseMinutes(t, r), I(t, r, "PTS"), N(r, "REB"), N(r, "OREB"), N(r, "DREB"), N(r, "AST"),
                N(r, "STL"), N(r, "BLK"), N(r, "TOV"), N(r, "PF"), I(t, r, "FGM"), N(r, "FGA"),
                N(r, "FG3M"), N(r, "FG3A"), I(t, r, "FTM"), N(r, "FTA"), N(r, "PLUS_MINUS")));
        }
        return old ? WithoutUnknownMinutes(result) : result;
    }

    /// <summary>playergamelogs: part of each game by player. NBA.com has a line that names no player (2017-18), which says nothing.</summary>
    public static IReadOnlyList<PlayerGameLine> FromPlayerGameLogs(StatsTable t, string season) =>
        FromPlayerGameLog(new StatsTable(t.Name, t.Headers, t.Rows.Where(r => t.Get<int?>(r, "PLAYER_ID") is not null).ToList()), season);

    /// <summary>teamgamelogs: part of each game by team. Who was at home isn't said.</summary>
    public static IReadOnlyList<TeamGameLine> FromTeamGameLogs(StatsTable t)
    {
        // Whole numbers, but some come as "19.0".
        int V(JsonElement[] row, string col) => (int)Math.Round(t.Get<double?>(row, col) ?? 0);
        return t.Rows.Where(r => !InProgress(t, r)).Select(r => new TeamGameLine(t.Get<string>(r, "GAME_ID"), t.Get<int>(r, "TEAM_ID"), false, t.Get<string?>(r, "WL") == "W",
            V(r, "PTS"), V(r, "REB"), V(r, "OREB"), V(r, "DREB"), V(r, "AST"), V(r, "STL"), V(r, "BLK"), V(r, "TOV"), V(r, "PF"), V(r, "FGM"), V(r, "FGA"),
            V(r, "FG3M"), V(r, "FG3A"), V(r, "FTM"), V(r, "FTA"), V(r, "PLUS_MINUS"))).ToList();
    }

    /// <summary>
    /// NBA.com writes 0 for minutes nobody recorded. A real 0 is a player on the court for seconds, in a game where the
    /// others' minutes add up to a full one (240).
    /// </summary>
    private static List<PlayerGameLine> WithoutUnknownMinutes(List<PlayerGameLine> lines)
    {
        var sums = lines.GroupBy(l => (l.GameId, l.TeamId)).ToDictionary(g => g.Key, g => g.Sum(l => l.Min ?? 0));
        return lines.Select(l => l.Min is 0 && sums[(l.GameId, l.TeamId)] < 235 ? l with { Min = null } : l).ToList();
    }

    /// <summary>leagueleaders with totals: a season's official numbers for each player listed.</summary>
    public static IReadOnlyList<OfficialTotals> FromLeagueLeaders(StatsTable t)
    {
        var stats = StatKeys.Basic.Where(t.Headers.Contains).ToList();
        return t.Rows.Select(r => new OfficialTotals(t.Get<int>(r, "PLAYER_ID"), t.Get<int?>(r, "GP") ?? 0,
            stats.ToDictionary(s => s, s => t.Get<double?>(r, s)))).ToList();
    }

    public static IReadOnlyList<Player> FromCommonAllPlayers(StatsTable t)
    {
        var result = new List<Player>();
        foreach (var r in t.Rows)
        {
            var from = t.Get<int?>(r, "FROM_YEAR");
            var to = t.Get<int?>(r, "TO_YEAR");
            if (from == null || to == null) continue;
            result.Add(new Player(t.Get<int>(r, "PERSON_ID"), t.Get<string?>(r, "DISPLAY_FIRST_LAST") ?? "", from.Value, to.Value));
        }
        return result;
    }

    /// <summary>playerindex: every player's position ("G", "F-C"). Players without one are left out.</summary>
    public static IReadOnlyList<(int PlayerId, string Position)> FromPlayerIndex(StatsTable t) =>
        t.Rows.Select(r => (t.Get<int>(r, "PERSON_ID"), (t.Get<string?>(r, "POSITION") ?? "").Trim())).Where(p => p.Item2.Length > 0).ToList();

    public static IReadOnlyList<StandingRow> FromStandings(StatsTable t, string season)
    {
        var result = new List<StandingRow>();
        foreach (var r in t.Rows)
        {
            var conference = t.Get<string?>(r, "Conference")?.Trim() ?? "";
            if (conference.Length == 0 && t.Headers.Contains("Division")) conference = Side(t.Get<string?>(r, "Division")?.Trim() ?? "", season);
            var team = t.Get<int>(r, "TeamID");
            // NBA.com puts Syracuse, always an Eastern team, in the Western Division twice.
            if (team == Syracuse && season is ("1951-52" or "1955-56")) conference = "East";
            result.Add(new StandingRow(season, team, conference,
                t.Get<int?>(r, "PlayoffRank") ?? 0, t.Get<int>(r, "WINS"), t.Get<int>(r, "LOSSES"), t.Get<double>(r, "WinPCT"),
                t.Get<double?>(r, "ConferenceGamesBack") ?? 0,
                S(t, r, "HOME"), S(t, r, "ROAD"), S(t, r, "L10"), S(t, r, "strCurrentStreak")));
        }
        return result.Count > 0 && result.All(r => r.ConfRank == 0) ? Ranked(result) : result;
    }

    private const int Syracuse = 1610612755; // the 76ers

    /// <summary>The oldest seasons come without places, and with odd games behind: both follow from the wins and losses.</summary>
    private static List<StandingRow> Ranked(List<StandingRow> rows) => rows.GroupBy(r => r.Conference).SelectMany(side =>
    {
        var order = side.OrderByDescending(r => r.WinPct).ThenByDescending(r => r.Wins).ThenBy(r => r.TeamId).ToList();
        return order.Select(r => r with
        {
            ConfRank = 1 + order.Count(o => o.WinPct > r.WinPct),
            GamesBack = (order[0].Wins - r.Wins + (r.Losses - order[0].Losses)) / 2.0,
        });
    }).ToList();

    /// <summary>
    /// The conference a division belongs to, for seasons NBA.com has none for. Until 1969-70 there were only an Eastern and
    /// a Western Division, but for 1949-50, whose Central Division stood by itself.
    /// </summary>
    private static string Side(string division, string season) => division switch
    {
        "Central" when season == "1949-50" => "Central",
        "East" or "Eastern" or "Atlantic" or "Central" => "East",
        "West" or "Western" or "Midwest" or "Pacific" => "West",
        _ => division,
    };

    /// <summary>
    /// The league schedule (scheduleleaguev2): Regular Season (002…), Playoffs (004…) and NBA Cup final (006…) games only, with
    /// their labels. The date is gameDateEst's (Eastern) day, as in the logs. An entry with an unreadable id, date or
    /// team is skipped; nothing here throws for odd data.
    /// </summary>
    public static IReadOnlyList<ScheduledGame> FromSchedule(JsonElement root, string season)
    {
        var result = new List<ScheduledGame>();
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("leagueSchedule", out var schedule) || schedule.ValueKind != JsonValueKind.Object
            || !schedule.TryGetProperty("gameDates", out var dates) || dates.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var day in dates.EnumerateArray())
        {
            if (day.ValueKind != JsonValueKind.Object || !day.TryGetProperty("games", out var games)
                || games.ValueKind != JsonValueKind.Array) continue;
            foreach (var g in games.EnumerateArray())
                if (ScheduleGame(g, season) is { } game) result.Add(game);
        }
        return result;
    }

    /// <summary>
    /// The teams named by the games <see cref="FromSchedule"/> keeps, one per team for <paramref name="season"/>, in first-seen order.
    /// Stored the way the game logs store them: no city and the full name ("Miami Heat"). A team without a readable
    /// city, name and tricode is left out.
    /// </summary>
    public static IReadOnlyList<TeamSeason> ScheduleTeams(JsonElement root, string season)
    {
        var result = new List<TeamSeason>();
        var seen = new HashSet<int>();
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("leagueSchedule", out var schedule) || schedule.ValueKind != JsonValueKind.Object
            || !schedule.TryGetProperty("gameDates", out var dates) || dates.ValueKind != JsonValueKind.Array)
            return [];

        foreach (var day in dates.EnumerateArray())
        {
            if (day.ValueKind != JsonValueKind.Object || !day.TryGetProperty("games", out var games)
                || games.ValueKind != JsonValueKind.Array) continue;
            foreach (var g in games.EnumerateArray())
            {
                if (ScheduleGame(g, season) == null) continue;
                foreach (var side in new[] { "homeTeam", "awayTeam" })
                {
                    if (TeamId(g, side) is not { } id || id <= 0 || !seen.Add(id)) continue;
                    var team = g.GetProperty(side);
                    var city = Str(team, "teamCity")?.Trim();
                    var name = Str(team, "teamName")?.Trim();
                    var tricode = Str(team, "teamTricode")?.Trim();
                    if (string.IsNullOrEmpty(city) || string.IsNullOrEmpty(name) || string.IsNullOrEmpty(tricode)) continue;
                    result.Add(new TeamSeason(id, season, "", TeamNames.Display(city, name), tricode));
                }
            }
        }
        return result;
    }

    private static ScheduledGame? ScheduleGame(JsonElement g, string season)
    {
        if (g.ValueKind != JsonValueKind.Object) return null;
        var id = Str(g, "gameId");
        if (id is not { Length: 10 } || !id.All(char.IsAsciiDigit)) return null;
        var seasonType = id[..3] switch
        {
            "002" => SeasonTypes.Regular,
            "004" => SeasonTypes.Playoffs,
            "006" => SeasonTypes.Cup,
            _ => null,
        };
        if (seasonType == null) return null;

        var est = Str(g, "gameDateEst");
        if (est is not { Length: >= 10 }
            || !DateOnly.TryParseExact(est[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return null;

        var home = TeamId(g, "homeTeam");
        var away = TeamId(g, "awayTeam");
        if (home is not > 0 || away is not > 0) return null;

        var status = g.TryGetProperty("gameStatus", out var st) && st.ValueKind == JsonValueKind.Number
            && st.TryGetInt32(out var n) && n is >= GameStatus.Scheduled and <= GameStatus.Final
            ? n : GameStatus.Scheduled;
        if (Str(g, "postponedStatus") == "Y") status = GameStatus.Postponed;

        DateTimeOffset? start = null;
        var tbd = string.Equals(Str(g, "gameStatusText")?.Trim(), "TBD", StringComparison.OrdinalIgnoreCase);
        if (!tbd && Str(g, "gameDateTimeUTC") is { } utc
            && DateTimeOffset.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t))
            start = t;

        var arena = Text(g, "arenaName");
        if (string.Equals(arena, "TBD", StringComparison.OrdinalIgnoreCase)) arena = null;

        return new ScheduledGame(id, season, seasonType, date, home.Value, away.Value, start, status,
            Text(g, "gameLabel"), Text(g, "gameSubLabel"),
            arena, arena == null ? null : Text(g, "arenaCity"));
    }

    private static string? Text(JsonElement o, string name) => Str(o, name)?.Trim() is { Length: > 0 } s ? s : null;

    private static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? TeamId(JsonElement g, string side) =>
        g.TryGetProperty(side, out var team) && team.ValueKind == JsonValueKind.Object
        && team.TryGetProperty("teamId", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var n)
            ? n : null;

    private static int I(StatsTable t, JsonElement[] r, string col) => t.Get<int?>(r, col) ?? 0;

    private static string S(StatsTable t, JsonElement[] r, string col) => t.Get<string?>(r, col)?.Trim() ?? "";

    public static PlayerBio? FromCommonPlayerInfo(StatsTable t, DateTimeOffset fetchedAt)
    {
        if (t.Rows.Count == 0) return null;
        var r = t.Rows[0];
        var birth = t.Get<string?>(r, "BIRTHDATE");
        DateOnly? birthDate = birth is { Length: >= 10 }
            && DateOnly.TryParseExact(birth[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;
        return new PlayerBio(t.Get<int>(r, "PERSON_ID"), birthDate,
            t.Get<string?>(r, "POSITION") ?? "", t.Get<string?>(r, "HEIGHT") ?? "", t.Get<string?>(r, "WEIGHT") ?? "",
            t.Get<string?>(r, "SCHOOL") ?? "", t.Get<string?>(r, "COUNTRY") ?? "",
            DraftPart(t, r, "DRAFT_YEAR"), DraftPart(t, r, "DRAFT_ROUND"), DraftPart(t, r, "DRAFT_NUMBER"), fetchedAt);
    }

    /// <summary>A player's awards: one row for each award and season, weekly and monthly ones counted. Awards Pivot leaves out are skipped.</summary>
    public static IReadOnlyList<PlayerAward> FromPlayerAwards(StatsTable t, int playerId)
    {
        var rows = new List<PlayerAward>();
        foreach (var r in t.Rows)
        {
            var season = S(t, r, "SEASON");
            if (AwardKinds.CodeOf(S(t, r, "DESCRIPTION")) is not { } code || AwardKinds.EndYear(season) == 0) continue;
            var no = int.TryParse(S(t, r, "ALL_NBA_TEAM_NUMBER"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 3 ? n : (int?)null;
            rows.Add(new PlayerAward(playerId, code, season, no, S(t, r, "TEAM"), 1, AwardKinds.Get(code).Often ? AwardDate(t, r) : ""));
        }
        // Listed twice in a season only means twice for the awards that are given out often.
        return rows.GroupBy(a => (a.Award, a.Season)).Select(g => g.First() with
        {
            Times = AwardKinds.Get(g.Key.Award).Often ? g.Count() : 1,
            Dates = string.Join(',', g.Select(a => a.Dates).Where(d => d.Length > 0).Distinct().Order(StringComparer.Ordinal)),
        }).ToList();
    }

    // "01/01/2005", "2/1/2014" or "2004-11-14T00:00:00".
    private static string AwardDate(StatsTable t, JsonElement[] row)
    {
        foreach (var column in new[] { "MONTH", "WEEK" })
            if (t.Headers.Contains(column) && DateTime.TryParse(S(t, row, column), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                return at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return "";
    }

    /// <summary>Shots, in NBA.com's order. A shot from a zone Pivot doesn't know goes by its value and distance.</summary>
    public static IReadOnlyList<Shot> FromShots(StatsTable t) => t.Rows.Select(r =>
    {
        var three = S(t, r, "SHOT_TYPE").StartsWith('3');
        var zone = ShotZones.Parse(S(t, r, "SHOT_ZONE_BASIC")) ?? (three ? ShotZone.AboveBreak : ShotZone.MidRange);
        return new Shot(I(t, r, "PLAYER_ID"), I(t, r, "TEAM_ID"), (short)I(t, r, "LOC_X"), (short)I(t, r, "LOC_Y"), I(t, r, "SHOT_MADE_FLAG") == 1, three, zone,
            (byte)I(t, r, "PERIOD"), (short)(60 * I(t, r, "MINUTES_REMAINING") + I(t, r, "SECONDS_REMAINING")), int.TryParse(S(t, r, "GAME_ID"), NumberStyles.None, CultureInfo.InvariantCulture, out var game) ? game : 0);
    }).ToList();

    /// <summary>The league's makes and tries by zone; NBA.com splits each zone by side and distance.</summary>
    public static IReadOnlyDictionary<ShotZone, ZoneCount> FromZoneAverages(StatsTable t) => t.Rows
        .Select(r => (Zone: ShotZones.Parse(S(t, r, "SHOT_ZONE_BASIC")), Made: I(t, r, "FGM"), Tried: I(t, r, "FGA"))).Where(x => x.Zone is not null)
        .GroupBy(x => x.Zone!.Value).ToDictionary(g => g.Key, g => new ZoneCount(g.Sum(x => x.Made), g.Sum(x => x.Tried)));

    /// <summary>Every draft pick. A zero is NBA.com's way of saying that a number isn't known.</summary>
    public static IReadOnlyList<DraftPick> FromDraftHistory(StatsTable t)
    {
        static int? Known(int? n) => n is > 0 ? n : null;
        var rows = new List<DraftPick>();
        foreach (var r in t.Rows)
        {
            if (!int.TryParse(S(t, r, "SEASON"), NumberStyles.None, CultureInfo.InvariantCulture, out var year)) continue;
            rows.Add(new DraftPick(I(t, r, "PERSON_ID"), S(t, r, "PLAYER_NAME"), year, Known(t.Get<int?>(r, "ROUND_NUMBER")), Known(t.Get<int?>(r, "ROUND_PICK")),
                Known(t.Get<int?>(r, "OVERALL_PICK")), I(t, r, "TEAM_ID"), $"{S(t, r, "TEAM_CITY")} {S(t, r, "TEAM_NAME")}".Trim(), S(t, r, "ORGANIZATION")));
        }
        return rows;
    }

    private static int? DraftPart(StatsTable t, JsonElement[] row, string column) =>
        int.TryParse(t.Get<string?>(row, column), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static DateOnly ParseDate(string s)
    {
        var date = s.Length >= 10 ? s[..10] : s;
        return DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>MIN is a JSON number, a numeric string, "MM:SS", or null.</summary>
    private static double ParseMinutes(StatsTable t, JsonElement[] row)
    {
        var s = t.Get<string?>(row, "MIN")?.Trim();
        if (string.IsNullOrEmpty(s)) return 0;
        var colon = s.IndexOf(':');
        if (colon >= 0)
        {
            return double.TryParse(s[..colon], NumberStyles.Float, CultureInfo.InvariantCulture, out var m)
                   && double.TryParse(s[(colon + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec)
                ? m + sec / 60
                : throw new NbaApiException($"Column 'MIN' in {t.Name} has an unreadable value '{s}'");
        }
        return t.Get<double>(row, "MIN");
    }
}
