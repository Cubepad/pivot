using Pivot.Core.Data;
using Pivot.Core.Playoffs;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class PlayoffsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-playoffs-{Guid.NewGuid():N}.db");
    private readonly List<GameSummary> _games = [];
    private DateOnly _day = new(2025, 4, 19);

    public void Dispose() => File.Delete(_path);

    // Team ids 1-10 are the East's and 11-20 the West's, in the order of their ranks.
    private static List<StandingRow> Standings(string season = "2024-25", Func<int, int>? rank = null) =>
        Enumerable.Range(1, 20).Select(id => new StandingRow(season, id, id <= 10 ? "East" : "West",
            rank?.Invoke(id) ?? (id - 1) % 10 + 1, 60 - id, 22 + id, 0.7 - id / 100.0, 0, "", "", "", "")).ToList();

    private static List<TeamSeason> Teams(string season = "2024-25") =>
        Enumerable.Range(1, 20).Select(id => new TeamSeason(id, season, "", "Team " + id, "T" + id)).ToList();

    /// <summary>A series in which <paramref name="a"/> hosts first and wins and loses as given.</summary>
    private void Series(int a, int b, int winsA, int winsB, string season = "2024-25")
    {
        for (var i = 0; i < winsA + winsB; i++)
        {
            // The loser of the series takes the first games, so the winner always wins the last.
            var wonByA = winsA > winsB ? i >= winsB : i < winsA;
            var home = i is 0 or 1 or 4 or 6;
            _games.Add(new GameSummary($"G{_games.Count:000}", season, SeasonTypes.Playoffs, _day = _day.AddDays(1), home ? a : b, "", "",
                wonByA == home ? 110 : 100, home ? b : a, "", "", wonByA == home ? 100 : 110));
        }
    }

    private PlayoffBracket Build(string season = "2024-25", Func<int, int>? rank = null) =>
        PlayoffBracket.Build(season, _games, Standings(season, rank), Teams(season))!;

    private void WholePlayoffs()
    {
        foreach (var east in new[] { 0, 10 })
        {
            Series(east + 1, east + 8, 4, 0);
            Series(east + 2, east + 7, 4, 1);
            Series(east + 3, east + 6, 2, 4);
            Series(east + 4, east + 5, 4, 3);
            Series(east + 1, east + 4, 4, 2);
            Series(east + 2, east + 6, 3, 4);
            Series(east + 1, east + 6, 4, 1);
        }
        Series(11, 1, 4, 3);
    }

    [Fact]
    public void AWholePlayoffs_FillsFifteenPlaces()
    {
        WholePlayoffs();
        var b = Build();
        Assert.Equal((15, false), (b.Series.Count, b.Projected));
        Assert.Equal(["T1 beat T8 4\u20130", "T4 beat T5 4\u20133", "T6 beat T3 4\u20132", "T2 beat T7 4\u20131"],
            b.Series.Where(s => s is { Round: 0, Conference: "East" }).OrderBy(s => s.Slot).Select(s => s.Summary()));
        Assert.Equal((1, 8), (b.At(0, "East", 0)!.Top!.Seed, b.At(0, "East", 0)!.Bottom!.Seed));
        Assert.Equal("T6 beat T2 4\u20133", b.At(1, "East", 1)!.Summary());
        Assert.Equal((2, 6), (b.At(1, "East", 1)!.Top!.Seed, b.At(1, "East", 1)!.Bottom!.Seed)); // better seed on top, whoever won
        Assert.Equal("T11 beat T1 4\u20133", b.Final.Summary());
        Assert.Equal("Team 11", b.Champion!.Name);
        Assert.Equal(["East First Round", "East Semifinals", "East Finals", "NBA Finals"], [b.At(0, "East", 0)!.Title, b.At(1, "East", 0)!.Title, b.At(2, "East", 0)!.Title, b.Final.Title]);
        Assert.Equal(7, b.Final.Games.Count);
    }

    [Fact]
    public void AnUnfinishedPlayoffs_LeavesPlacesOpen_AndMovesWinnersOn()
    {
        Series(1, 8, 4, 0);
        Series(4, 5, 2, 2);
        Series(2, 7, 1, 0);
        var b = Build();
        Assert.Equal("Tied", b.At(0, "East", 1)!.Summary().Contains("tied 2\u20132") ? "Tied" : b.At(0, "East", 1)!.Summary());
        Assert.Equal("T2 lead T7 1\u20130", b.At(0, "East", 3)!.Summary());
        Assert.Null(b.At(0, "East", 2)!.Top);
        var semi = b.At(1, "East", 0)!;
        Assert.Equal((1, null, "To be decided"), (semi.Top!.TeamId, semi.Bottom, semi.Summary()));
        Assert.Null(b.Champion);
        Assert.Equal(4, b.Series.Count(s => s is { Conference: "West", Round: 0, Top: null }));
    }

    [Fact]
    public void BestOfFive_UntilTheFirstRoundOf2003()
    {
        Series(1, 8, 3, 1, "2001-02");
        Assert.Equal(1, Build("2001-02").At(0, "East", 0)!.Winner!.TeamId);
        _games.Clear();
        Series(1, 8, 3, 1, "2002-03");
        Assert.Null(Build("2002-03").At(0, "East", 0)!.Winner);
    }

    [Fact]
    public void Seeds_ComeFromThePairings_WhenThePlayInOrTiesChangedTheRanks()
    {
        // Ninth in the East won its way in as the eighth seed; third and fourth share a rank.
        Series(1, 9, 4, 1);
        Series(2, 7, 4, 1);
        Series(3, 6, 4, 1);
        Series(4, 5, 4, 1);
        var b = Build(rank: id => id == 4 ? 3 : (id - 1) % 10 + 1);
        Assert.Equal((9, 8), (b.At(0, "East", 0)!.Bottom!.TeamId, b.At(0, "East", 0)!.Bottom!.Seed));
        Assert.Equal((4, 4), (b.At(0, "East", 1)!.Top!.TeamId, b.At(0, "East", 1)!.Top!.Seed));
    }

    [Fact]
    public void WithoutPlayoffGames_ItIsAProjectionFromTheStandings()
    {
        var b = Build();
        Assert.True(b.Projected);
        Assert.Equal(["T1 v T8", "T4 v T5", "T3 v T6", "T2 v T7"], b.Series.Where(s => s is { Round: 0, Conference: "East" }).OrderBy(s => s.Slot).Select(s => s.Summary()));
        Assert.Null(PlayoffBracket.Build("2024-25", [], [], []));
    }

    [Fact]
    public async Task ViewModel_OpensTheLatestPlayoffs_AndItsFinals()
    {
        WholePlayoffs();
        using (var db = Open())
        {
            db.Migrate();
            db.UpsertTeamSeasons(Teams().Concat(Teams("2025-26")));
            db.ReplaceStandings("2024-25", Standings());
            db.ReplaceStandings("2025-26", Standings("2025-26"));
            db.UpsertPlayers([new Player(1, "Star One", 2015, 2025), new Player(2, "One Night", 2015, 2025)]);
            db.UpsertGames(_games.Select(g => new Game(g.GameId, g.Season, g.SeasonType, g.Date, g.HomeTeamId, g.AwayTeamId, g.HomePts, g.AwayPts)));
            var finals = _games.TakeLast(7).ToList();
            db.UpsertPlayerGameLines(finals.Select(g => Line(g.GameId, 1, 11, 25)).Append(Line(finals[0].GameId, 2, 11, 50)));
        }
        var vm = new PlayoffsViewModel(Open, () => new DateOnly(2025, 12, 1));
        vm.Load();
        Assert.Equal(["2025-26", "2024-25"], vm.SeasonOptions);
        Assert.Equal(("2024-25", 3), (vm.Season, vm.Selected!.Round));

        vm.Select(0, "East", 0);
        Assert.Equal(1, vm.Selected!.Top!.TeamId);
        vm.Load(); // a sync ended: the same series stays open
        Assert.Equal((0, "East", 0), (vm.Selected!.Round, vm.Selected.Conference, vm.Selected.Slot));

        vm.Load("2025-26");
        Assert.True(vm.Bracket!.Projected);
        Assert.Equal(0, vm.Selected!.Round);

        await vm.LoadChampions();
        var champion = Assert.Single(vm.Champions);
        Assert.Equal(("2024-25", 11, 1, "4\u20133", 1), (champion.Season, champion.Winner.TeamId, champion.Loser.TeamId, champion.Score, champion.Title));

        Assert.Empty(vm.CupWinners);
        using (var db = Open())
            db.UpsertGames([new Game("C1", "2024-25", SeasonTypes.Cup, new(2024, 12, 17), 1, 2, 81, 97), new Game("C2", "2025-26", SeasonTypes.Cup, new(2025, 12, 16), 1, 3, 124, 113),
                new Game("C3", "2026-27", SeasonTypes.Cup, new(2026, 12, 15), 1, 3, null, null)]);
        await vm.LoadChampions();
        Assert.Equal(["2025-26: Team 1 beat the Team 3 124\u2013113", "2024-25: Team 2 beat the Team 1 97\u201381"], vm.CupWinners.Select(c => c.ToString()));
        Assert.Equal(("C1", 2, "T2"), (vm.CupWinners[1].GameId, vm.CupWinners[1].WinnerId, vm.CupWinners[1].WinnerAbbr));

        vm.Load("2024-25");
        await vm.LoadLeaders();
        Assert.Null(vm.Error);
        Assert.False(vm.LeadersLoading);
        Assert.Equal(SeasonTypes.Playoffs, vm.LeadersQuery!.SeasonType);
    }

    [Fact]
    public void ViewModel_WithoutAnyData_ShowsNothing()
    {
        using (var db = Open()) db.Migrate();
        var vm = new PlayoffsViewModel(Open, () => new DateOnly(2025, 12, 1));
        vm.Load();
        Assert.Equal((0, "", null, null), (vm.SeasonOptions.Count, vm.Season, vm.Bracket, vm.Selected));
    }

    // ---- Before 1983-84 ----

    private string Titles(PlayoffBracket b) => string.Join(", ", b.Series.OrderBy(s => s.Round).ThenBy(s => s.Conference).ThenBy(s => s.Slot)
        .Select(s => $"{s.Title}: {s.Summary()}"));

    [Fact]
    public void AnOldBracket_IsReadBackFromTheFinals_WithByes()
    {
        _day = new(1977, 4, 12);
        Series(3, 6, 2, 0, "1976-77"); // the East's 1 and 2 begin a round later
        Series(4, 5, 2, 1, "1976-77");
        Series(1, 4, 4, 2, "1976-77");
        Series(2, 3, 1, 4, "1976-77");
        Series(1, 3, 4, 0, "1976-77");
        Series(12, 13, 4, 2, "1976-77");
        Series(12, 1, 4, 2, "1976-77");
        var b = Build("1976-77");
        Assert.True(b.Old);
        Assert.Equal(7, b.Series.Count);
        Assert.Equal((12, 1), (b.Final!.Winner!.TeamId, b.Final.Loser!.TeamId));
        Assert.Equal(["East First Round", "East First Round", "East Semifinals", "East Semifinals", "East Finals"],
            b.Series.Where(s => s.Conference == "East").OrderBy(s => s.Round).Select(s => s.Title));
        Assert.Equal("West Finals", b.Series.Single(s => s.Conference == "West").Title);
        Assert.All(b.Series, s => Assert.Null(s.Top!.Seed));
        // Each first round series leads to the winner's place in the next one.
        foreach (var s in b.Series.Where(s => s.Round == 0))
            Assert.Contains(s.Winner!.TeamId, new[] { b.At(1, "East", s.Slot / 2)!.Top!.TeamId, b.At(1, "East", s.Slot / 2)!.Bottom!.TeamId });
    }

    [Fact]
    public void TheFirstPostseasons_HadTheirOwnRounds()
    {
        _day = new(1947, 4, 2);
        Series(2, 13, 2, 1, "1946-47");
        Series(3, 12, 2, 0, "1946-47");
        Series(2, 3, 2, 0, "1946-47");
        Series(11, 1, 4, 2, "1946-47");
        Series(2, 11, 4, 1, "1946-47");
        Assert.Equal(["Quarterfinals", "Quarterfinals", "Semifinals", "Semifinals", "NBA Finals"], Build("1946-47").Series.OrderBy(s => s.Round).Select(s => s.Title));
    }

    [Fact]
    public void ARoundRobin_IsNotASeries()
    {
        _day = new(1954, 3, 16);
        foreach (var side in new[] { 0, 10 })
        {
            Series(side + 1, side + 2, 1, 1, "1953-54");
            Series(side + 1, side + 3, 2, 0, "1953-54");
            Series(side + 2, side + 3, 2, 0, "1953-54");
            Series(side + 1, side + 2, 2, 0, "1953-54");
        }
        Series(11, 1, 4, 3, "1953-54");
        var b = Build("1953-54");
        Assert.NotNull(b.Note);
        Assert.Equal("East Division Finals: T1 beat T2 2\u20130, West Division Finals: T11 beat T12 2\u20130, NBA Finals: T11 beat T1 4\u20133", Titles(b));
    }

    [Fact]
    public async Task TitlesByTeam_ListEveryTeam_AndFormerNames()
    {
        foreach (var (season, champion, year) in new[] { ("1946-47", 99, 1947), ("1947-48", 11, 1948), ("1948-49", 11, 1949), ("1949-50", 11, 1950), ("1951-52", 11, 1952), ("1952-53", 2, 1953) })
        {
            _day = new(year, 4, 1);
            Series(champion, 1, 4, 2, season);
        }
        using (var db = Open())
        {
            db.Migrate();
            string[] seasons = ["1946-47", "1947-48", "1948-49", "1949-50", "1951-52", "1952-53"];
            db.UpsertTeamSeasons(seasons.SelectMany(s => Teams(s)).Select(t => t is { TeamId: 11, Season: "1947-48" } ? t with { Name = "Old Eleven" } : t)
                .Append(new TeamSeason(99, "1946-47", "", "Gone Team", "GON")));
            foreach (var s in seasons) db.ReplaceStandings(s, Standings(s));
            db.UpsertGames(_games.Select(g => new Game(g.GameId, g.Season, g.SeasonType, g.Date, g.HomeTeamId, g.AwayTeamId, g.HomePts, g.AwayPts)));
            db.UpsertGames(Enumerable.Range(1, 10).Select(i => new Game("R" + i, "1952-53", SeasonTypes.Regular, new(1952, 12, 1), i, i + 10, 80, 70)));
            db.UpsertPlayers([new Player(1, "Top Scorer", 1946, 1952)]);
            db.UpsertPlayerGameLines(_games.TakeLast(6).Select(g => Line(g.GameId, 1, 2, 25) with { Min = null, Reb = null }));
        }
        var vm = new PlayoffsViewModel(Open, () => new DateOnly(2025, 12, 1));
        await vm.LoadChampions();
        Assert.Null(vm.Error);
        Assert.Equal(("", 21), (vm.TitlesSince, vm.Titles.Count)); // twenty teams and the champion that is gone
        Assert.Equal([(1, 11, 4), (2, 99, 1), (2, 2, 1), (4, 1, 0)], vm.Titles.Take(4).Select(t => (t.Rank, t.TeamId, t.Titles)));
        Assert.Equal(("1948\u20131950, 1952", "1 as the Old Eleven"), (vm.Titles[0].Years, vm.Titles[0].Detail));
        Assert.Equal("No longer in the NBA", vm.Titles[1].Detail);
        Assert.Equal(("\u2013", "6 Finals", "Never in the Finals"), (vm.Titles[3].RankText, vm.Titles[3].FinalsText, vm.Titles[^1].FinalsText));
        Assert.Equal("1951-52 \u00b7 4th title", vm.Champions[1].SeasonText);
        // No performance scores then: the Finals' top scorer.
        Assert.Equal(("Top Scorer", null, 25.0, null), (vm.Champions[0].Best!.Name, vm.Champions[0].Best!.Score, vm.Champions[0].Best!.Pts, vm.Champions[0].Best!.Reb));
    }

    [Fact]
    public async Task Titles_SayWhereTheyStart_WhileOlderSeasonsAreMissing()
    {
        WholePlayoffs();
        using (var db = Open())
        {
            db.Migrate();
            db.UpsertTeamSeasons(Teams());
            db.ReplaceStandings("2024-25", Standings());
            db.UpsertGames(_games.Select(g => new Game(g.GameId, g.Season, g.SeasonType, g.Date, g.HomeTeamId, g.AwayTeamId, g.HomePts, g.AwayPts)));
        }
        var vm = new PlayoffsViewModel(Open, () => new DateOnly(2025, 12, 1));
        await vm.LoadChampions();
        Assert.Equal("2024-25", vm.TitlesSince);
    }

    private PivotDb Open() => new($"Data Source={_path};Pooling=False");

    private static PlayerGameLine Line(string game, int player, int team, int pts) =>
        new(game, player, team, 36, pts, 8, 1, 7, 6, 1, 1, 2, 2, 9, 18, 2, 5, 5, 6, 5);
}
