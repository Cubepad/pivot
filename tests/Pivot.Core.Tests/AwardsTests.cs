using System.Text.Json;
using Pivot.Core.Awards;
using Pivot.Core.Data;
using Pivot.Core.Nba;
using Pivot.Core.StatSearch;
using Pivot.Core.Tests.Fakes;

namespace Pivot.Core.Tests;

public sealed class AwardsTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 23);
    private static readonly string[] AwardHeaders = ["PERSON_ID", "FIRST_NAME", "LAST_NAME", "TEAM", "DESCRIPTION", "ALL_NBA_TEAM_NUMBER", "SEASON"];
    private static readonly string[] DraftHeaders = ["PERSON_ID", "PLAYER_NAME", "SEASON", "ROUND_NUMBER", "ROUND_PICK", "OVERALL_PICK", "TEAM_ID", "TEAM_CITY", "TEAM_NAME", "ORGANIZATION"];

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-awards-{Guid.NewGuid():N}.db");
    private readonly FakeStatsClient _client = new();
    private readonly Clock _clock = new();

    private PivotDb Open() => new($"Data Source={_path};Pooling=False");

    public AwardsTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons([new(1610612739, "2008-09", "Cleveland", "Cavaliers", "CLE"), new(1610612747, "2026-27", "Los Angeles", "Lakers", "LAL"), new(1610612739, "2026-27", "Cleveland", "Cavaliers", "CLE")]);
        db.UpsertPlayers([new(2544, "LeBron James", 2003, 2026), new(893, "Michael Jordan", 1984, 2002), new(201939, "Stephen Curry", 2009, 2026), new(5, "Nobody Much", 1990, 1991)]);
        db.UpsertGames([new Game("A", "2008-09", "Regular Season", new(2009, 1, 5), 1610612739, 1610612747, 120, 110)]);
        db.UpsertPlayerGameLines([new PlayerGameLine("A", 2544, 1610612739, 35, 28, 10, 2, 8, 7, 1, 1, 0, 2, 10, 14, 3, 5, 5, 6, 8)]);
        db.ReplaceAwards(2544, [new(2544, "MVP", "2008-09", null, "Cleveland Cavaliers", 1), new(2544, "MVP", "2011-12", null, "Miami Heat", 1), new(2544, "ALLSTAR", "2008-09", null, "", 1),
            new(2544, "ALLNBA", "2008-09", 1, "Cleveland Cavaliers", 1), new(2544, "CHAMPION", "2019-20", null, "Los Angeles Lakers", 1), new(2544, "POTW", "2008-09", null, "Cleveland Cavaliers", 7), new(2544, "GOLD", "2008", null, "", 1)], _clock.Now);
        db.ReplaceAwards(893, [new(893, "MVP", "1987-88", null, "Chicago Bulls", 1), new(893, "MVP", "1990-91", null, "Chicago Bulls", 1), new(893, "MVP", "1991-92", null, "Chicago Bulls", 1),
            new(893, "FMVP", "1990-91", null, "Chicago Bulls", 1), new(893, "ALLSTAR", "2002-03", null, "Washington Wizards", 1), new(893, "HOF", "2009", null, "", 1)], _clock.Now);
        db.ReplaceDraft([new(2544, "LeBron James", 2003, 1, 1, 1, 1610612739, "Cleveland Cavaliers", "Saint Vincent-Saint Mary"), new(201939, "Stephen Curry", 2009, 1, 7, 7, 1610612744, "Golden State Warriors", "Davidson"),
            new(893, "Michael Jordan", 1984, 1, 3, 3, 1610612741, "Chicago Bulls", "North Carolina"), new(9, "Old Timer", 1950, null, null, null, 1610612747, "Minneapolis Lakers", "Duke")]);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" }) if (File.Exists(f)) File.Delete(f);
    }

    private static StatsTable Table(string name, string[] headers, params object?[][] rows) =>
        new(name, headers, rows.Select(r => r.Select(v => JsonSerializer.SerializeToElement(v)).ToArray()).ToList());

    private AwardsService Service() => new(_client, Open, () => Today, _clock, TimeSpan.Zero);

    // ---- Reading NBA.com ----

    [Fact]
    public void Awards_AreReadCountedAndTrimmed()
    {
        var t = Table("PlayerAwards", AwardHeaders,
            [1, "A", "B", "Lakers", "All-NBA", "2", "2009-10"], [1, "A", "B", "Lakers", "NBA Player of the Week", null, "2009-10"], [1, "A", "B", "Lakers", "NBA Player of the Week", null, "2009-10"],
            [1, "A", "B", "Lakers", "NBA Most Valuable Player", "(null)", "2009-10"], [1, "A", "B", "Lakers", "NBA Sporting News Most Valuable Player of the Year", null, "2009-10"], [1, "A", "B", "", "Olympic Gold Medal", null, "2008"],
            [1, "A", "B", "Lakers", "NBA Champion", null, "2009-10"], [1, "A", "B", "Lakers", "NBA Champion", null, "2009-10"], [1, "A", "B", "Lakers", "Something New", null, "2009-10"], [1, "A", "B", "Lakers", "NBA All-Star", null, null]);
        Assert.Equal([("ALLNBA", 2, 1), ("POTW", (int?)null, 2), ("MVP", null, 1), ("GOLD", null, 1), ("CHAMPION", null, 1)], Mappers.FromPlayerAwards(t, 1).Select(a => (a.Award, a.TeamNo, a.Times)));
    }

    [Fact]
    public void MonthlyAndWeeklyAwards_SayWhen()
    {
        string[] headers = [.. AwardHeaders, "MONTH", "WEEK"];
        object?[] Won(string what, string season, string? month, string? week) => [1, "A", "B", "Lakers", what, null, season, month, week];
        var t = Table("PlayerAwards", headers,
            Won("NBA Player of the Month", "2013-14", "2/1/2014", null), Won("NBA Player of the Month", "2013-14", "12/01/2013", null),
            Won("NBA Defensive Player of the Month", "2013-14", "11/01/2013", null), Won("NBA Rookie of the Month", "2013-14", null, null),
            Won("NBA Player of the Week", "2013-14", null, "2013-11-28T00:00:00"), Won("NBA Player of the Week", "2013-14", null, "2013-11-14T00:00:00"));
        var awards = Mappers.FromPlayerAwards(t, 2544);
        Assert.Equal([("POTM", 2, "Dec, Feb"), ("DPOTM", 1, "November"), ("ROTM", 1, ""), ("POTW", 2, "Nov 14, Nov 28")], awards.Select(a => (a.Award, a.Times, a.When)));

        using (var db = Open())
        {
            db.ReplaceAwards(2544, awards, _clock.Now);
            Assert.Equal(awards.OrderBy(a => a.Award), db.GetAwards(2544).OrderBy(a => a.Award));
        }
        Assert.Equal("Defensive Player of the Month \u00b7 November", Assert.Single(Run("lebron defensive player of the month").Rows).What);
        Assert.Equal("Player of the Month \u00d72 \u00b7 Dec, Feb", Assert.Single(Run("lebron player of the month").Rows).What);
    }

    [Theory]
    [InlineData("NBA Finals Most Valuable Player", "FMVP")]
    [InlineData("NBA All-Star Most Valuable Player", "ASMVP")]
    [InlineData("Western Conference Finals Most Valuable Player", "CFMVP")]
    [InlineData("NBA Cup Most Valuable Player", "CUPMVP")]
    [InlineData("NBA Cup All-Tournament Team", "CUPTEAM")]
    [InlineData("NBA Defensive Player of the Month", "DPOTM")]
    [InlineData("NBA Sporting News Rookie of the Year", null)]
    [InlineData("IBM Award", null)]
    public void Wording_BecomesACode(string text, string? code) => Assert.Equal(code, AwardKinds.CodeOf(text));

    [Theory]
    [InlineData("2003-04", 2004)]
    [InlineData("1999-00", 2000)]
    [InlineData("2008", 2008)]
    [InlineData("", 0)]
    public void EndYear_IsTheYearItIsKnownBy(string season, int year) => Assert.Equal(year, AwardKinds.EndYear(season));

    [Fact]
    public void Draft_ZeroMeansNotKnown()
    {
        var t = Table("DraftHistory", DraftHeaders, [1, "A", "1950", 0, 0, 0, 5, "Tri-Cities", "Blackhawks", "Duke"], [2, "B", "2003", 1, 1, 1, 6, "Cleveland", "Cavaliers", null]);
        Assert.Equal([new DraftPick(1, "A", 1950, null, null, null, 5, "Tri-Cities Blackhawks", "Duke"), new DraftPick(2, "B", 2003, 1, 1, 1, 6, "Cleveland Cavaliers", "")], Mappers.FromDraftHistory(t));
    }

    // ---- Service ----

    private void Answer() => _client.TablesWhen = c => c.Endpoint switch
    {
        "playerawards" => [Table("PlayerAwards", AwardHeaders, [int.Parse(c.Parameters["PlayerID"]), "A", "B", "Lakers", "NBA All-Star", null, "2025-26"])],
        "drafthistory" => [Table("DraftHistory", DraftHeaders, [7, "New Pick", "2026", 1, 1, 1, 5, "X", "Y", "Z"])],
        _ => null,
    };

    [Fact]
    public async Task Ensure_AsksOnce_AndAgainOnlyWhenOld()
    {
        Answer();
        Assert.True(await Service().EnsureAsync(2544, default));
        Assert.Empty(_client.Calls);
        _clock.Now = _clock.Now.AddDays(8);
        Assert.True(await Service().EnsureAsync(2544, default)); // still playing: after a week
        Assert.True(await Service().EnsureAsync(893, default)); // retired: not for a year
        Assert.Equal("2544", Assert.Single(_client.Calls).Parameters["PlayerID"]);
        using var db = Open();
        Assert.Equal("2025-26", Assert.Single(db.GetAwards(2544)).Season);
    }

    [Fact]
    public async Task Ensure_Offline_KeepsWhatIsStored()
    {
        _client.AlwaysThrow = new NbaApiException("offline", null);
        _clock.Now = _clock.Now.AddDays(8);
        Assert.True(await Service().EnsureAsync(2544, default));
        Assert.False(await Service().EnsureAsync(201939, default)); // never asked about
        Assert.False(await Service().EnsureAsync(123456, default)); // no such player
        using var db = Open();
        Assert.Equal(7, db.GetAwards(2544).Count);
    }

    [Fact]
    public async Task Run_FetchesTheDraftAndEveryoneDue_BestKnownFirst()
    {
        Answer();
        using (var db = Open())
            db.UpsertPlayerGameLines([new PlayerGameLine("A", 5, 1610612747, 35, 4, 0, 0, 0, 0, 0, 0, 0, 0, 2, 2, 0, 0, 0, 0, 0)]);
        await Service().RunAsync(default);
        Assert.Equal(["drafthistory", "playerawards 5", "playerawards 201939"], _client.Calls.Select(c => $"{c.Endpoint} {c.Parameters.GetValueOrDefault("PlayerID")}".Trim()));
        using (var db = Open())
        {
            Assert.Equal((4, 4), db.AwardProgress());
            Assert.Equal(2026, db.LatestDraftYear());
        }
        _client.Calls.Clear();
        await Service().RunAsync(default);
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public async Task Run_StopsWhenNbaComIsAway_AndAnEmptyDraftNeverWipesTheStoredOne()
    {
        using (var db = Open()) db.UpsertPlayers(Enumerable.Range(100, 20).Select(i => new Player(i, $"P {i}", 2000, 2001)));
        _client.TablesWhen = c => c.Endpoint == "drafthistory" ? [Table("DraftHistory", DraftHeaders)] : null;
        _client.ThrowWhen = c => c.Endpoint == "playerawards" ? new NbaApiException("HTTP 403", 403) : null;
        await Service().RunAsync(default);
        Assert.Equal(3, _client.Calls.Count(c => c.Endpoint == "playerawards"));
        using var after = Open();
        Assert.Equal(2009, after.LatestDraftYear());
    }

    [Fact]
    public void Honours_GroupByAward_BestFirst()
    {
        using var db = Open();
        var h = Honour.From(db.GetAwards(2544));
        Assert.Equal(["2\u00d7 MVP", "Champion", "All-NBA", "All-Star", "Olympic gold", "7\u00d7 Player of the Week"], h.Select(x => x.Text));
        Assert.Equal(["2008-09", "2011-12"], h[0].Seasons);
    }

    [Fact]
    public void AnHonoursQuestion_IsReadBackAsThatAward()
    {
        foreach (var kind in AwardKinds.All)
        {
            var read = Read(new Honour(kind, 1, []).Question("LeBron James"));
            Assert.Equal((kind.Code, "LeBron James", 0), (read?.Query.Award, read?.Query.Players.FirstOrDefault()?.Name, read?.Unread.Count));
        }
    }

    // ---- Questions ----

    private HonourParse? Read(string text)
    {
        using var db = Open();
        return HonourQuestions.Read(db, text, Today);
    }

    private HonourResult Run(string text)
    {
        using var db = Open();
        return HonourRunner.Run(db, HonourQuestions.Read(db, text, Today)!.Query);
    }

    [Theory]
    [InlineData("which year was for example lebron all star", "ALLSTAR", "LeBron James", null, null)]
    [InlineData("What years was LeBron James an All-Star?", "ALLSTAR", "LeBron James", null, null)]
    [InlineData("lebron all star appearances", "ALLSTAR", "LeBron James", null, null)]
    [InlineData("how many mvps does michael jordan have", "MVP", "Michael Jordan", null, null)]
    [InlineData("who won mvp in 2011", "MVP", "", 2011, 2011)]
    [InlineData("2009 mvp", "MVP", "", 2009, 2009)]
    [InlineData("mvp 2008-09", "MVP", "", 2009, 2009)]
    [InlineData("finals mvps since 2010", "FMVP", "", 2010, null)]
    [InlineData("all stars in the 90s", "ALLSTAR", "", 1990, 1999)]
    [InlineData("all-stars last season", "ALLSTAR", "", 2026, 2026)]
    [InlineData("defensive player of the year winners from 2010 to 2015", "DPOY", "", 2010, 2015)]
    [InlineData("rookie of the year last 5 years", "ROY", "", 2022, null)]
    [InlineData("last 3 mvps", "MVP", "", 2024, null)]
    [InlineData("lebron rings", "CHAMPION", "LeBron James", null, null)]
    [InlineData("how many championships has lebron won", "CHAMPION", "LeBron James", null, null)]
    [InlineData("curry awards", null, "Stephen Curry", null, null)]
    [InlineData("hall of famers 2009", "HOF", "", 2009, 2009)]
    [InlineData("michael jordan hall of fame", "HOF", "Michael Jordan", null, null)]
    public void AwardQuestions_AreUnderstood(string text, string? award, string player, int? first, int? last)
    {
        var read = Read(text)!;
        Assert.Equal((HonourShow.Awards, award, player, first, last), (read.Query.Show, read.Query.Award, string.Join(",", read.Query.Players.Select(p => p.Name)), read.Query.FirstYear, read.Query.LastYear));
        Assert.Empty(read.Unread);
    }

    [Theory]
    [InlineData("most mvps", "MVP", 1)]
    [InlineData("who has the most all star selections ever", "ALLSTAR", 1)]
    [InlineData("players with 3 or more mvps", "MVP", 3)]
    [InlineData("players with at least 2 finals mvps", "FMVP", 2)]
    [InlineData("most rings", "CHAMPION", 1)]
    public void Counting_IsUnderstood(string text, string award, int least)
    {
        var q = Read(text)!.Query;
        Assert.Equal((HonourShow.Counts, award, least), (q.Show, q.Award, q.MinTimes));
    }

    [Theory]
    [InlineData("when was stephen curry drafted", "Stephen Curry", null, null, null, null)]
    [InlineData("what pick was curry", null, null, null, null, null)]
    [InlineData("first overall picks since 2000", "", 1, 1, 2000, null)]
    [InlineData("2003 draft", "", null, null, 2003, 2003)]
    [InlineData("draft class of 2003", "", null, null, 2003, 2003)]
    [InlineData("top 5 picks in 2009", "", 1, 5, 2009, 2009)]
    [InlineData("lottery picks 2009", "", 1, 14, 2009, 2009)]
    [InlineData("7th pick in the 2009 draft", "", 7, 7, 2009, 2009)]
    [InlineData("number 1 picks", "", 1, 1, null, null)]
    [InlineData("draft", "", null, null, 2009, 2009)]
    public void DraftQuestions_AreUnderstood(string text, string? player, int? from, int? to, int? first, int? last)
    {
        var q = Read(text)?.Query;
        if (player is null) { Assert.Null(q); return; } // "pick" alone is too vague to be about the draft
        Assert.Equal((HonourShow.Draft, player, from, to, first, last), (q!.Show, string.Join(",", q.Players.Select(p => p.Name)), q.FirstPick, q.LastPick, q.FirstYear, q.LastYear));
    }

    [Fact]
    public void Draft_ByTeamAndCollege()
    {
        Assert.Equal("LeBron James", Assert.Single(Run("cavaliers draft picks").Rows).Player);
        Assert.Equal(("1984", "Pick 3 \u00b7 North Carolina"), Run("players drafted from north carolina").Rows.Select(r => (r.Lead, r.What)).Single());
        Assert.Equal("Pick not recorded \u00b7 Duke", Run("players drafted from duke").Rows.Single().What);
        Assert.Equal("Michael Jordan", Assert.Single(Run("north carolina first round picks").Rows).Player);
    }

    [Theory]
    [InlineData("40 point games by all stars this season")]
    [InlineData("players averaging 25 points")]
    [InlineData("stats after the all star break")]
    [InlineData("nba champions 2016")]
    [InlineData("how many championships do the lakers have")]
    [InlineData("best rookies this season")]
    [InlineData("mvp race")]
    [InlineData("rookie of the year ladder")]
    [InlineData("undrafted players with 20 points")]
    [InlineData("scoring champion")]
    [InlineData("triple doubles in championship games")]
    [InlineData("first round playoff games with 40 points")]
    [InlineData("")]
    public void OtherQuestions_AreLeftToTheStatsReader(string text) => Assert.Null(Read(text));

    [Fact]
    public void Answers()
    {
        var stars = Run("what years was lebron an all star");
        var row = Assert.Single(stars.Rows);
        Assert.Equal(("2008-09", "All-Star", "Cleveland Cavaliers", 28.0), (row.Lead, row.What, row.Team, row.Pts));
        Assert.False(stars.IsPartial); // his are all in, whoever else's aren't
        Assert.Equal("1 All-Star selection", HonourRunner.Count(stars));

        var most = Run("most mvps");
        Assert.Equal([("Michael Jordan", "3\u00d7", "1988, 1991, 1992"), ("LeBron James", "2\u00d7", "2009, 2012")], most.Rows.Select(r => (r.Player, r.Lead, r.What)));
        Assert.True(most.IsPartial);
        Assert.Equal("Michael Jordan", Assert.Single(Run("players with 3 mvps").Rows).Player);

        Assert.Equal("All-NBA First Team", Assert.Single(Run("all nba first team 2009").Rows).What);
        Assert.Equal("LeBron James", Assert.Single(Run("cavaliers all stars").Rows).Player);
        Assert.Empty(Run("lakers all stars").Rows);
        Assert.Empty(Run("all nba second team 2009").Rows);
        Assert.Equal("Los Angeles Lakers", Assert.Single(Run("lebron championships with the lakers").Rows).Team);
        Assert.Contains("Player of the Week \u00d77", Run("lebron awards").Rows.Select(r => r.What));
        Assert.Equal(("2003", "Pick 1 \u00b7 Saint Vincent-Saint Mary"), Run("lebron draft").Rows.Select(r => (r.Lead, r.What)).Single());
    }

    [Fact]
    public void Spans_JoinThreeYearsOrMore() => Assert.Equal("2009, 2010, 2012\u20132014", HonourRunner.Spans([2009, 2010, 2012, 2013, 2014]));
}
