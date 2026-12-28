using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class SavedViewModelTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-saved-{Guid.NewGuid():N}.db");
    private readonly string _cs;

    public SavedViewModelTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = Open();
        db.Migrate();
        db.UpsertPlayers(new[] { new Player(1, "Ann One", 2000, 2020), new Player(2, "Bob Two", 2000, 2020) });
    }

    public void Dispose()
    {
        try { File.Delete(_path); } catch { }
    }

    private PivotDb Open() => new(_cs);

    [Fact]
    public async Task Saved_list_newest_first_and_delete()
    {
        long older, newer;
        using (var db = Open())
        {
            older = db.SaveComparison("Old one", new[] { 2, 1 }, new[] { "2024-25", "2024-25" }, "Career", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
            newer = db.SaveComparison("New one", new[] { 1, 99, 2 }, new[] { "2024-25", "2024-25", "2024-25" }, "Season", new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        }
        var vm = new SavedViewModel(Open);
        vm.Load();
        Assert.Equal(new[] { newer, older }, vm.Items.Select(i => i.Id));
        Assert.Equal("Ann One, Bob Two", vm.Items[0].PlayersText);
        Assert.Equal("Bob Two, Ann One", vm.Items[1].PlayersText);
        Assert.Equal("Career", vm.Items[1].Mode);

        await vm.Delete(newer);
        Assert.Equal(new[] { older }, vm.Items.Select(i => i.Id));
    }

    [Fact]
    public void A_comparison_has_each_players_averages()
    {
        AddGame(); // Ann: 28, 10 and 9 for Boston in 2025-26; Bob has never played
        long season, career, head;
        using (var db = Open())
        {
            db.UpsertGames([new Game("G0", "2024-25", "Regular Season", new(2025, 1, 5), 1610612747, 1610612738, 120, 110)]);
            db.UpsertPlayerGameLines([new PlayerGameLine("G0", 1, 1610612747, 30, 18, 4, 2, 2, 1, 1, 0, 0, 2, 10, 14, 3, 5, 5, 6, 8)]);
            career = db.SaveComparison("Career", [1, 2], new string[2], "Career", DateTimeOffset.UnixEpoch);
            head = db.SaveComparison("Head", [1], ["2025-26"], "HeadToHead", DateTimeOffset.UnixEpoch);
            season = db.SaveComparison("Season", [1], ["2003-04"], "Season", DateTimeOffset.UnixEpoch);
        }
        var vm = new SavedViewModel(Open);
        vm.Load();
        IReadOnlyList<SavedFace> Faces(long id) => vm.Items.Single(i => i.Id == id).Faces!;

        Assert.Equal(new SavedFace(1, "Ann One", 1610612738, "2025-26", 28, 10, 9), Faces(season).Single()); // no such season: their latest
        Assert.Equal(new SavedFace(1, "Ann One", 1610612738, "2025-26", 23, 7, 5), Faces(career)[0]);
        Assert.Equal(new SavedFace(2, "Bob Two", 0, "", null, null, null), Faces(career)[1]);
        Assert.Null(Faces(head).Single().Pts);

        var before = vm.Items.ToList();
        vm.Load();
        Assert.Equal(before, vm.Items); // read again with nothing new: equal, so the cards stay
    }

    private void AddGame()
    {
        using var db = Open();
        db.UpsertTeamSeasons([new(1610612747, "2025-26", "", "Los Angeles Lakers", "LAL"), new(1610612738, "2025-26", "", "Boston Celtics", "BOS")]);
        db.UpsertGames([new Game("G1", "2025-26", "Regular Season", new(2026, 1, 5), 1610612747, 1610612738, 120, 110),
            new Game("G2", "2025-26", "Regular Season", new(2026, 1, 7), 1610612738, 1610612747, 99, 90)]);
        db.UpsertPlayerGameLines([new PlayerGameLine("G1", 1, 1610612738, 35.6, 28, 10, 2, 8, 9, 1, 0, 0, 2, 10, 14, 3, 5, 5, 6, 8)]);
    }

    [Fact]
    public async Task Games_performances_and_favourite_teams_are_listed_latest_saved_first()
    {
        AddGame();
        var at = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);
        var marks = new SavedMarks(Open, () => at = at.AddMinutes(1));
        var changes = 0;
        marks.Changed += (_, _) => changes++;
        marks.Set("G1", 0, true);
        marks.Set("G2", 0, true);
        marks.Set("G1", 0, true); // again: keeps its place
        marks.Set("G1", 1, true);
        marks.Set("missing", 0, true); // a game that isn't synced is skipped, not a crash
        marks.Set("G2", 1, true); // no line in that game
        Assert.Equal(6, changes);

        var vm = new SavedViewModel(Open, () => new DateOnly(2026, 2, 1));
        await vm.SetFavourite(1610612738, true);
        await vm.SetFavourite(1610612747, true);
        Assert.Equal(new[] { "G2", "G1" }, vm.Games.Select(g => g.GameId));
        Assert.All(vm.Games, g => Assert.EndsWith(" \u00b7 " + g.Date.ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture), g.Status)); // any season, so the day shows
        Assert.Equal(new[] { "BOS", "LAL" }, vm.Teams.Select(t => t.Abbr));
        var p = Assert.Single(vm.Performances);
        Assert.Equal(("Ann One", "BOS", 28, 10, 9), (p.Name, p.TeamAbbr, p.Pts, p.Reb, p.Ast));
        Assert.Equal("at LAL \u00b7 L 110\u2013120", p.GameText);
        Assert.Equal("10/14 FG \u00b7 3/5 3PT \u00b7 5/6 FT", p.ShootingText);
        Assert.Equal("84.1% TS \u00b7 1 STL \u00b7 36 MIN", p.OtherText);

        await vm.SetFavourite(1610612738, false);
        Assert.Equal(new[] { "LAL" }, vm.Teams.Select(t => t.Abbr));
    }

    [Fact]
    public async Task Favourite_players_show_their_season_until_removed()
    {
        AddGame();
        using (var db = Open()) // traded after G1
        {
            db.UpsertPlayerGameLines([new PlayerGameLine("G2", 1, 1610612747, 24.4, 12, 4, 1, 3, 1, 0, 0, 0, 1, 4, 10, 1, 4, 3, 4, -2)]);
            db.SetPlayerPositions([(1, "G-F")]);
        }
        var vm = new SavedViewModel(Open, () => new DateOnly(2026, 2, 1));
        await vm.SetFavouritePlayer(2, true);
        await vm.SetFavouritePlayer(1, true);
        Assert.Equal([new FavouritePlayer(2, "Bob Two", 0, "", "", null)], vm.Players.Take(1)); // hasn't played
        var ann = vm.Players[1];
        Assert.Equal(("Ann One", "LAL", "2025-26", 2), (ann.Name, ann.TeamAbbr, ann.Season, ann.Averages!.Games)); // the new team, both teams' games
        Assert.Equal(("20.0", "7.0", "5.0", "30.0", "+3.0", "G-F"), (ann.Averages.Pts, ann.Averages.Reb, ann.Averages.Ast, ann.Averages.Min, ann.Averages.PlusMinus, ann.Averages.Line!.Position));
        var before = vm.Players;
        vm.Load();
        Assert.Equal(before, vm.Players); // equal, so the cards stay
        Assert.Empty(vm.Performances); // a favourite isn't a saved performance
        Assert.Empty(vm.Teams);
        await vm.SetFavouritePlayer(2, false);
        Assert.Equal(["Ann One"], vm.Players.Select(p => p.Name));
    }

    [Fact]
    public async Task A_newer_load_takes_over_from_one_still_reading()
    {
        AddGame();
        using var gate = new ManualResetEventSlim();
        var opened = 0;
        var vm = new SavedViewModel(() =>
        {
            if (Interlocked.Increment(ref opened) == 1) gate.Wait();
            return Open();
        }, () => new DateOnly(2026, 2, 1));
        var first = vm.LoadAsync();
        SpinWait.SpinUntil(() => Volatile.Read(ref opened) == 1);
        Assert.True(await vm.SetFavourite(1610612738, true));
        var shown = vm.Teams;
        gate.Set();
        Assert.False(await first);
        Assert.Same(shown, vm.Teams);
        Assert.Equal(["BOS"], vm.Teams.Select(t => t.Abbr));
    }

    [Fact]
    public void Marks_tell_a_game_from_a_performance_and_survive_a_restart()
    {
        var marks = new SavedMarks(Open);
        marks.Set("G1", 7, true);
        Assert.False(marks.IsSaved("G1"));
        Assert.True(marks.IsSaved("G1", 7));
        Assert.True(new SavedMarks(Open).IsSaved("G1", 7));
        marks.Set("G1", 7, false);
        Assert.False(new SavedMarks(Open).IsSaved("G1", 7));
    }

    [Fact]
    public void A_failed_save_changes_nothing()
    {
        var fail = false;
        var marks = new SavedMarks(() => fail ? throw new InvalidOperationException("disk") : Open());
        Assert.False(marks.IsSaved("G1"));
        fail = true;
        Assert.Throws<InvalidOperationException>(() => marks.Set("G1", 0, true));
        Assert.False(marks.IsSaved("G1"));
    }
}
