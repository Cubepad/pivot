using Pivot.Core.Data;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class StandingsViewModelTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-standings-{Guid.NewGuid():N}.db");
    private readonly string _cs;

    public StandingsViewModelTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = Open();
        db.Migrate();
    }

    public void Dispose()
    {
        try { File.Delete(_path); } catch { }
    }

    private PivotDb Open() => new(_cs);

    private static StandingRow Row(string season, int team, string conf, int rank, int w, int l, double gb = 0, string streak = "W 1") =>
        new(season, team, conf, rank, w, l, (double)w / (w + l), gb, $"{w / 2}-{l / 2}", $"{w - w / 2}-{l - l / 2}", "5-5", streak);

    private void SeedSeason(string season)
    {
        using var db = Open();
        // Seeded deliberately in reverse rank order.
        db.ReplaceStandings(season, new[]
        {
            Row(season, 4, "West", 2, 50, 32, 2, "L 3"),
            Row(season, 3, "West", 1, 52, 30, 0, "W 5"),
            Row(season, 2, "East", 2, 45, 37, 5, "W 1"),
            Row(season, 1, "East", 1, 50, 32, 0, "L 1"),
        });
        db.UpsertTeamSeasons(new[]
        {
            new TeamSeason(1, season, "Boston", "Boston Celtics", "BOS"),
            new TeamSeason(2, season, "New York", "New York Knicks", "NYK"),
            new TeamSeason(3, season, "Denver", "Denver Nuggets", "DEN"),
            new TeamSeason(4, season, "Phoenix", "Phoenix Suns", "PHX"),
        });
    }

    [Fact]
    public void Favourites_are_marked_in_every_view()
    {
        SeedSeason("2026-27");
        var team = NewVm().Rows[1].TeamId;
        using (var db = Open()) FavouriteTeams.Set(db, team, true);
        var vm = NewVm();
        Assert.Equal(team, Assert.Single(vm.Rows, r => r.Favourite).TeamId);
        Assert.Contains(", favourite, ", vm.Rows[1].ToString());
        vm.View = "League";
        Assert.Equal(team, Assert.Single(vm.Rows, r => r.Favourite).TeamId);
        using (var db = Open()) FavouriteTeams.Set(db, team, false);
        vm.Refresh();
        Assert.DoesNotContain(vm.Rows, r => r.Favourite);
    }

    private StandingsViewModel NewVm() => new(Open, () => new DateOnly(2026, 12, 17));

    [Fact]
    public void Defaults_to_current_season_and_East_by_rank()
    {
        SeedSeason("2025-26");
        var vm = NewVm();
        Assert.Equal("2026-27", vm.SelectedSeason);
        Assert.Equal("East", vm.View);
        Assert.True(vm.IsEmpty);

        vm.SelectedSeason = "2025-26";
        Assert.False(vm.IsEmpty);
        Assert.Equal(new[] { 1, 2 }, vm.Rows.Select(r => r.Rank));
        Assert.Equal(new[] { "Boston Celtics", "New York Knicks" }, vm.Rows.Select(r => r.Team));
        Assert.Equal("BOS", vm.Rows[0].Abbreviation);
    }

    [Fact]
    public void Rows_carry_their_team_id_for_the_team_link()
    {
        SeedSeason("2025-26");
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        Assert.Equal(new[] { 1, 2 }, vm.Rows.Select(r => r.TeamId));
        vm.View = "League";
        Assert.Equal(new[] { 3, 1, 4, 2 }, vm.Rows.Select(r => r.TeamId));
    }

    [Fact]
    public void League_view_sorts_by_win_pct()
    {
        SeedSeason("2025-26");
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        vm.View = "League";
        Assert.Equal(new[] { "Denver Nuggets", "Boston Celtics", "Phoenix Suns", "New York Knicks" }, vm.Rows.Select(r => r.Team));
        Assert.Equal(new[] { 1, 2, 3, 4 }, vm.Rows.Select(r => r.Rank));
        Assert.Equal(new[] { 0.0, 2.0, 2.0, 7.0 }, vm.Rows.Select(r => r.GamesBack));
    }

    [Fact]
    public void Rows_carry_their_zone_for_shading()
    {
        SeedSeason("2025-26");
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        Assert.All(vm.Rows, r => Assert.Equal(StandingsZone.Playoff, r.Zone));

        vm.View = "League";
        Assert.All(vm.Rows, r => Assert.Equal(StandingsZone.None, r.Zone));
    }

    [Fact]
    public void SortBy_same_column_twice_flips_direction()
    {
        SeedSeason("2025-26");
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        vm.SortBy("Wins");
        Assert.True(vm.SortDescending);
        Assert.Equal("Wins", vm.SortColumn);
        Assert.Equal(new[] { 50, 45 }, vm.Rows.Select(r => r.Wins));
        vm.SortBy("Wins");
        Assert.False(vm.SortDescending);
        Assert.Equal(new[] { 45, 50 }, vm.Rows.Select(r => r.Wins));
    }

    [Fact]
    public void SortBy_streak_orders_win_streaks_above_loss_streaks()
    {
        SeedSeason("2025-26");
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        vm.View = "League";
        vm.SortBy("Streak");
        Assert.Equal(new[] { "W 5", "W 1", "L 1", "L 3" }, vm.Rows.Select(r => r.Streak));
    }

    [Fact]
    public void Changing_view_resets_sort_to_rank()
    {
        SeedSeason("2025-26");
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        vm.SortBy("Wins");
        vm.View = "West";
        Assert.Equal("Rank", vm.SortColumn);
        Assert.False(vm.SortDescending);
        Assert.Equal(new[] { 1, 2 }, vm.Rows.Select(r => r.Rank));
    }

    [Fact]
    public void Team_names_use_that_seasons_name()
    {
        using (var db = Open())
        {
            db.ReplaceStandings("2007-08", new[] { Row("2007-08", 1610612760, "West", 1, 20, 62) });
            db.UpsertTeamSeasons(new[] { new TeamSeason(1610612760, "2007-08", "Seattle", "Seattle SuperSonics", "SEA") });
        }
        var vm = NewVm();
        vm.SelectedSeason = "2007-08";
        vm.View = "West";
        Assert.Equal("Seattle SuperSonics", Assert.Single(vm.Rows).Team);
    }

    [Fact]
    public void Missing_team_season_falls_back_to_team_id()
    {
        using (var db = Open())
            db.ReplaceStandings("2025-26", new[] { Row("2025-26", 99, "East", 1, 10, 10) });
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        var row = Assert.Single(vm.Rows);
        Assert.Equal("Team 99", row.Team);
        Assert.Equal("", row.Abbreviation);
    }

    [Fact]
    public void Season_with_no_data_shows_empty_list()
    {
        var vm = NewVm();
        vm.SelectedSeason = "1996-97";
        Assert.Empty(vm.Rows);
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public void Load_never_throws_when_db_fails()
    {
        var vm = new StandingsViewModel(() => throw new InvalidOperationException("boom"), () => new DateOnly(2026, 12, 17));
        Assert.Empty(vm.Rows);
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public void Construction_loads_current_season_exactly_once()
    {
        SeedSeason("2026-27");
        var opens = 0;
        var vm = new StandingsViewModel(() => { opens++; return Open(); }, () => new DateOnly(2026, 12, 17));
        Assert.Equal(1, opens);
        Assert.Equal(new[] { "Boston Celtics", "New York Knicks" }, vm.Rows.Select(r => r.Team));
    }

    [Fact]
    public void Opens_on_the_chosen_view_and_says_which_zones_it_marks()
    {
        SeedSeason("2026-27");
        var vm = new StandingsViewModel(Open, () => new DateOnly(2026, 12, 17), "League");
        Assert.Equal(("League", false, false), (vm.View, vm.HasZones, vm.HasPlayIn));
        Assert.Equal(1, vm.Rows[0].Rank);
        vm.View = "West";
        Assert.Equal((true, true), (vm.HasZones, vm.HasPlayIn));
        vm.SelectedSeason = "2010-11";
        Assert.Equal((true, false), (vm.HasZones, vm.HasPlayIn));
    }

    [Fact]
    public void Refresh_picks_up_new_rows_and_keeps_season_view_and_sort()
    {
        SeedSeason("2025-26");
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        vm.SortBy("Wins");
        using (var db = Open())
        {
            db.ReplaceStandings("2025-26", new[]
            {
                Row("2025-26", 1, "East", 2, 50, 32, 5, "L 1"),
                Row("2025-26", 2, "East", 3, 45, 37, 10, "W 1"),
                Row("2025-26", 5, "East", 1, 55, 27, 0, "W 2"),
            });
            db.UpsertTeamSeasons(new[] { new TeamSeason(5, "2025-26", "Milwaukee", "Milwaukee Bucks", "MIL") });
        }

        vm.Refresh();

        Assert.Equal("2025-26", vm.SelectedSeason);
        Assert.Equal("East", vm.View);
        Assert.Equal("Wins", vm.SortColumn);
        Assert.True(vm.SortDescending);
        Assert.Equal(new[] { 55, 50, 45 }, vm.Rows.Select(r => r.Wins));
    }

    [Fact]
    public void Refresh_touches_only_the_rows_that_changed()
    {
        SeedSeason("2025-26");
        using (var db = Open()) // results too: their lists are read anew each time
            db.UpsertGames([new Game("G1", "2025-26", "Regular Season", new(2026, 1, 5), 1, 2, 120, 110)]);
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        Assert.Equal([true], vm.Rows[0].Results!);
        var changes = 0;
        vm.Rows.CollectionChanged += (_, _) => changes++;

        vm.Refresh();
        Assert.Equal(0, changes);

        using (var db = Open()) // Boston wins again
            db.UpsertGames([new Game("G2", "2025-26", "Regular Season", new(2026, 1, 7), 3, 1, 100, 110)]);
        vm.Refresh();
        Assert.Equal(1, changes);
        Assert.Equal([true, true], vm.Rows[0].Results!);
    }

    [Fact]
    public void Reset_opens_the_page_afresh()
    {
        SeedSeason("2025-26");
        SeedSeason("2026-27");
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        vm.View = "League";
        vm.SortBy("Wins");

        vm.Reset("West");

        Assert.Equal(("2026-27", "West", "Rank", false), (vm.SelectedSeason, vm.View, vm.SortColumn, vm.SortDescending));
        Assert.Equal(new[] { 3, 4 }, vm.Rows.Select(r => r.TeamId));
    }

    [Theory]
    [InlineData(0.75, ".750")]
    [InlineData(1.0, "1.000")]
    [InlineData(0.0, ".000")]
    [InlineData(0.5, ".500")]
    public void FormatPct_is_nba_style(double v, string expected) =>
        Assert.Equal(expected, StandingsFormat.Pct(v));

    [Theory]
    [InlineData(0.0, "—")]
    [InlineData(2.5, "2.5")]
    [InlineData(10.0, "10.0")]
    public void FormatGb(double v, string expected) =>
        Assert.Equal(expected, StandingsFormat.GamesBack(v));

    [Theory]
    [InlineData(1, "East", "2025-26", StandingsZone.Playoff)]
    [InlineData(6, "West", "2020-21", StandingsZone.Playoff)]
    [InlineData(7, "West", "2020-21", StandingsZone.PlayIn)]
    [InlineData(10, "East", "2025-26", StandingsZone.PlayIn)]
    [InlineData(11, "East", "2025-26", StandingsZone.None)]
    [InlineData(7, "East", "2019-20", StandingsZone.Playoff)]
    [InlineData(8, "West", "1996-97", StandingsZone.Playoff)]
    [InlineData(9, "West", "2019-20", StandingsZone.None)]
    [InlineData(1, "League", "2025-26", StandingsZone.None)]
    [InlineData(8, "League", "2010-11", StandingsZone.None)]
    public void Zone_depends_on_rank_view_and_play_in_era(int rank, string view, string season, StandingsZone expected) =>
        Assert.Equal(expected, StandingsFormat.Zone(rank, view, season));

    [Fact]
    public void Rows_carry_their_last_results_and_a_team_without_games_has_none()
    {
        SeedSeason("2025-26");
        using (var db = Open())
            db.UpsertGames(new[]
            {
                new Game("G1", "2025-26", "Regular Season", new DateOnly(2026, 1, 5), 1, 3, 100, 98),
                new Game("G2", "2025-26", "Regular Season", new DateOnly(2026, 1, 7), 3, 1, 100, 98),
            });
        var vm = NewVm();
        vm.SelectedSeason = "2025-26";
        Assert.Equal(new[] { true, false }, vm.Rows[0].Results);
        Assert.Empty(vm.Rows[1].Results!);
        Assert.Equal("1, Boston Celtics, 50–32, last 10 5–5", vm.Rows[0].ToString());
    }
}
