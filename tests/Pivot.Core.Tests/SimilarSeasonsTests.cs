using Pivot.Core.Data;
using Pivot.Core.Players;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class SimilarSeasonsTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"pivot-similar-{Guid.NewGuid():N}.db");
    private PivotDb Open() => new($"Data Source={_file};Pooling=False");

    // Player 1 is the one asked about in 2026-27; 2 was his double in 2000-01, 3 is a different kind, 4 hardly played.
    public SimilarSeasonsTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons([new TeamSeason(1, "2026-27", "Boston", "Celtics", "BOS"), new TeamSeason(1, "2000-01", "Boston", "Celtics", "BOS"), new TeamSeason(1, "1965-66", "Boston", "Celtics", "BOS")]);
        db.UpsertPlayers([new Player(1, "Now Guard", 2020, 2026), new Player(2, "Then Guard", 1998, 2005), new Player(3, "Big Man", 1998, 2026), new Player(4, "Few Games", 2000, 2001), new Player(5, "Old Timer", 1960, 1966)]);
        Season("2026-27", 2026, 12, (1, 30, 5, 6, 1, 3), (3, 12, 14, 1, 1, 0));
        Season("2000-01", 2000, 12, (2, 29, 5, 6, 1, 3), (1, 28, 5, 6, 1, 3), (3, 13, 14, 1, 1, 0));
        db.UpsertPlayerGameLines([Line("2000-01 0", 4, 30, 5, 6, 1, 3)]);
        Season("1965-66", 1965, 12, (5, 30, 5, 6, null, null));
    }

    private static PlayerGameLine Line(string game, int player, int pts, int reb, int ast, int? stl, int? threes) =>
        new(game, player, 1, 34, pts, reb, null, null, ast, stl, stl, null, null, pts / 3, 20, threes, threes, 4, 5, null);

    private void Season(string season, int year, int games, params (int Player, int Pts, int Reb, int Ast, int? Stl, int? Threes)[] players)
    {
        using var db = Open();
        for (var i = 0; i < games; i++)
        {
            var id = $"{season} {i}";
            db.UpsertGames([new Game(id, season, "Regular Season", new DateOnly(year, 11, 1).AddDays(i), 1, 2, 100, 90)]);
            db.UpsertTeamGameLines(new[] { 1, 2 }.Select(t => new TeamGameLine(id, t, t == 1, t == 1, 100, 40, null, null, 20, 5, 5, 10, 20, 40, 80, 10, 30, 10, 15, 10)));
            db.UpsertPlayerGameLines(players.Select(p => Line(id, p.Player, p.Pts, p.Reb, p.Ast, p.Stl, p.Threes)));
        }
    }

    public void Dispose()
    {
        try { foreach (var f in new[] { _file, _file + "-wal", _file + "-shm" }) File.Delete(f); }
        catch (IOException) { /* the player's page is still reading its extras */ }
    }

    [Fact]
    public async Task The_closest_season_of_each_other_player_comes_first()
    {
        var found = await new SimilarSeasons(Open).FindAsync(1, "2026-27");
        Assert.Equal(("Now Guard", 30.0, "BOS"), (found.Own!.Name, found.Own.Averages.Pts, found.Own.TeamAbbr));
        // Not the player's own 2000-01, nor somebody with one game, nor a season without steals and threes; the big man once.
        Assert.Equal([("Then Guard", "2000-01"), ("Big Man", "2000-01")], found.Others.Select(o => (o.Name, o.Averages.Season)));
    }

    [Fact]
    public async Task A_season_without_steals_is_matched_on_what_was_counted()
    {
        var found = await new SimilarSeasons(Open).FindAsync(5, "1965-66");
        Assert.Null(found.Own!.Averages.Stl);
        Assert.Equal("Now Guard", found.Others[0].Name);
    }

    [Fact]
    public async Task Somebody_with_few_games_has_none()
    {
        Assert.Equal(SimilarSeasonList.None, await new SimilarSeasons(Open).FindAsync(4, "2000-01"));
        Assert.Equal(SimilarSeasonList.None, await new SimilarSeasons(Open).FindAsync(1, "1990-91"));
    }

    [Fact]
    public async Task Averages_are_stored_and_worked_out_again_after_new_games()
    {
        var similar = new SimilarSeasons(Open);
        await similar.FindAsync(1, "2026-27");
        using (var db = Open())
        {
            Assert.Equal(12, db.GetSeasonAverageCounts()["2026-27"]);
            db.UpsertPlayerGameLines([Line("2000-01 0", 2, 99, 5, 6, 1, 3)]); // the season has no new game, so it stays
            db.UpsertGames([new Game("NEW", "2026-27", "Regular Season", new DateOnly(2026, 12, 20), 1, 2, 100, 90)]);
            db.UpsertPlayerGameLines([Line("NEW", 1, 43, 5, 6, 1, 3)]);
        }
        var found = await similar.FindAsync(1, "2026-27");
        Assert.Equal((13, 31.0), (found.Own!.Averages.Games, found.Own.Averages.Pts));
        Assert.Equal(29.0, found.Others[0].Averages.Pts);
    }

    [Fact]
    public async Task Shooting_is_next_to_the_leagues()
    {
        await new SimilarSeasons(Open).FindAsync(1, "2026-27");
        using var db = Open();
        var own = db.GetSeasonAverages().Single(a => a is { PlayerId: 1, Season: "2026-27" });
        Assert.Equal(30 / (2 * (20 + 0.44 * 5)), own.Ts!.Value, 6);
        Assert.Equal(own.Ts.Value - 100 / (2 * (80 + 0.44 * 15)), own.RelativeTs!.Value, 6);
    }

    [Fact]
    public async Task The_players_page_shows_them_for_the_season_picked()
    {
        var vm = new PlayerViewModel(Open, new PlayerBioService(new Fakes.FakeStatsClient(), Open), () => new DateOnly(2026, 12, 21), similar: new SimilarSeasons(Open));
        vm.Load(1);
        Assert.Equal("2026-27", vm.Season);
        await vm.LoadSimilarAsync();
        Assert.Equal("Then Guard", vm.Similar.Others[0].Name);
        vm.Season = "2000-01";
        Assert.Empty(vm.Similar.Others);
        await vm.LoadSimilarAsync();
        Assert.Equal("2000-01", vm.Similar.Own!.Averages.Season);
    }
}
