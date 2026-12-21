using Pivot.Core.Data;
using Pivot.Core.Stats;

namespace Pivot.Core.Tests;

public class RelativeShootingTests
{
    private const string Reg = "Regular Season";

    private static PlayerGameRow Row(string season, int pts, int fga, int fta, string type = Reg)
    {
        var line = new PlayerGameLine("g", 1, 10, 30, pts, 0, 0, 0, 0, 0, 0, 0, 0, 0, fga, 0, 0, 0, fta, 0);
        return new PlayerGameRow(line, season, type, new DateOnly(2024, 11, 1), 99, true, true, 80, 20, 12, 240);
    }

    private static LeagueAverages League(params (string Season, double Ts)[] seasons) =>
        new(seasons.ToDictionary(s => (s.Season, Reg), s => s.Ts));

    [Fact]
    public void One_season_is_player_ts_minus_league_ts()
    {
        var league = League(("2024-25", 0.560));
        var rts = league.RelativeTs([Row("2024-25", 20, 15, 2)]);
        Assert.Equal(20 / (2 * 15.88) - 0.560, rts!.Value, 10);
        Assert.Equal(0.06972, rts.Value, 5);
        Assert.Equal("+7.0", StatFormat.Format("rTS%", rts, StatView.PerGame));
    }

    [Fact]
    public void Several_seasons_weight_the_league_by_true_shooting_attempts()
    {
        var league = League(("2023-24", 0.50), ("2024-25", 0.60));
        // tsa 10 and 30: league = (10 × 0.50 + 30 × 0.60) ÷ 40 = 0.575; player TS = 50 ÷ (2 × 40) = 0.625.
        var rts = league.RelativeTs([Row("2023-24", 20, 10, 0), Row("2024-25", 30, 30, 0)]);
        Assert.Equal(0.625 - 0.575, rts!.Value, 10);
    }

    [Fact]
    public void No_true_shooting_attempts_gives_null()
    {
        var rts = League(("2024-25", 0.56)).RelativeTs([Row("2024-25", 0, 0, 0)]);
        Assert.Null(rts);
        Assert.Equal("—", StatFormat.Format("rTS%", rts, StatView.PerGame));
        Assert.Null(League(("2024-25", 0.56)).RelativeTs([]));
    }

    [Fact]
    public void A_missing_league_season_gives_null()
    {
        var league = League(("2024-25", 0.56));
        Assert.Null(league.RelativeTs([Row("2024-25", 20, 15, 2), Row("2023-24", 10, 8, 0)]));
        Assert.Null(league.RelativeTs([Row("2024-25", 20, 15, 2, type: "Playoffs")]));
        Assert.Null(LeagueAverages.Empty.RelativeTs([Row("2024-25", 20, 15, 2)]));
    }

    [Fact]
    public void Rows_without_attempts_in_an_unknown_season_are_ignored()
    {
        var league = League(("2024-25", 0.56));
        var rts = league.RelativeTs([Row("2024-25", 20, 15, 2), Row("1999-00", 0, 0, 0)]);
        Assert.Equal(20 / (2 * 15.88) - 0.560, rts!.Value, 10);
    }

    [Fact]
    public void Ts_looks_up_season_and_type()
    {
        var league = League(("2024-25", 0.56));
        Assert.Equal(0.56, league.Ts("2024-25", Reg));
        Assert.Null(league.Ts("2024-25", "Playoffs"));
        Assert.Null(LeagueAverages.Empty.Ts("2024-25", Reg));
    }

    [Theory]
    [InlineData(-0.00004, "0.0")]
    [InlineData(0.00004, "0.0")]
    [InlineData(0.0, "0.0")]
    [InlineData(-0.0126, "−1.3")]
    [InlineData(0.042, "+4.2")]
    public void Format_is_signed_times_100_with_one_decimal(double value, string expected)
    {
        foreach (var view in Enum.GetValues<StatView>())
            Assert.Equal(expected, StatFormat.Format("rTS%", value, view));
    }
}
