using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.Tests;

public class TeamSplitsTests
{
    const int Me = 1;
    static int _n;

    static TeamGameRow G(string date, int pts, int opp, bool home = true, int oppId = 2, string type = "Regular Season", bool final = true) =>
        new(Me, "G" + (++_n).ToString("D4"), "2025-26", type, DateOnly.Parse(date), home, oppId, "OPP",
            final ? pts : null, final ? opp : null, null, null, 240);

    // Opponent rows for win% lookup: oppId with the given wins/losses in the season.
    static List<TeamGameRow> Season(int oppId, int wins, int losses)
    {
        var l = new List<TeamGameRow>();
        for (var i = 0; i < wins; i++) l.Add(new(oppId, "S" + oppId + "W" + i, "2025-26", "Regular Season", new DateOnly(2025, 11, 1), true, 9, "X", 100, 90, null, null, 240));
        for (var i = 0; i < losses; i++) l.Add(new(oppId, "S" + oppId + "L" + i, "2025-26", "Regular Season", new DateOnly(2025, 11, 1), true, 9, "X", 90, 100, null, null, 240));
        return l;
    }

    static SplitRow Row(IReadOnlyList<SplitRow> rows, string group, string label) =>
        rows.Single(r => r.Group == group && r.Label == label);

    [Fact]
    public void Home_and_away_split()
    {
        var games = new List<TeamGameRow>
        {
            G("2025-11-01", 110, 100, home: true),
            G("2025-11-03", 100, 105, home: true),
            G("2025-11-05", 99, 90, home: false),
        };
        var rows = TeamSplits.Compute(games, Season(2, 5, 5));
        var home = Row(rows, "Location", "Home");
        Assert.Equal((1, 1), (home.Wins, home.Losses));
        Assert.Equal(0.5, home.WinPct);
        Assert.Equal(105.0, home.Pts);
        Assert.Equal(102.5, home.OppPts);
        Assert.Equal(2.5, home.Net);
        var away = Row(rows, "Location", "Away");
        Assert.Equal((1, 0), (away.Wins, away.Losses));
        Assert.Equal(1.0, away.WinPct);
        Assert.Equal(9.0, away.Net);
        Assert.Equal(["Home", "Away"], rows.Where(r => r.Group == "Location").Select(r => r.Label));
    }

    [Fact]
    public void Exactly_500_opponent_counts_as_500_or_better()
    {
        var season = Season(2, 5, 5).Concat(Season(3, 4, 6)).ToList();
        var games = new List<TeamGameRow>
        {
            G("2025-11-01", 100, 90, oppId: 2),
            G("2025-11-03", 100, 90, oppId: 3),
        };
        var rows = TeamSplits.Compute(games, season);
        Assert.Equal(1, Row(rows, "Opponent", "vs .500 or better").Wins);
        Assert.Equal(1, Row(rows, "Opponent", "vs under .500").Wins);
    }

    [Fact]
    public void Close_games_include_overtime_by_final_margin()
    {
        var games = new List<TeamGameRow>
        {
            G("2025-11-01", 125, 120),  // OT-ish 5 -> close
            G("2025-11-03", 100, 106),  // 6 -> other
            G("2025-11-05", 99, 100),   // 1 -> close loss
        };
        var rows = TeamSplits.Compute(games, Season(2, 5, 5));
        var close = Row(rows, "Margin", "Close (5 or fewer)");
        Assert.Equal((1, 1), (close.Wins, close.Losses));
        var other = Row(rows, "Margin", "Other");
        Assert.Equal((0, 1), (other.Wins, other.Losses));
    }

    [Fact]
    public void Back_to_back_is_second_of_consecutive_days_and_counts_a_playoff_first_game()
    {
        var games = new List<TeamGameRow>
        {
            G("2025-10-22", 100, 90),                                   // first game: rested
            G("2025-10-23", 100, 90),                                   // b2b
            G("2025-10-25", 100, 110),                                  // rested
            G("2025-10-26", 100, 90, type: "Play-In Tournament"),       // not counted, but makes next a b2b
            G("2025-10-27", 100, 90),                                   // b2b
            G("2025-10-28", 100, 90, final: false),                     // not final: counted nowhere, still precedes
            G("2025-10-29", 100, 90),                                   // b2b (previous game not final but exists)
        };
        var rows = TeamSplits.Compute(games, Season(2, 5, 5));
        var b2b = Row(rows, "Rest", "Back-to-back");
        Assert.Equal((3, 0), (b2b.Wins, b2b.Losses));
        var rested = Row(rows, "Rest", "Rested");
        Assert.Equal((1, 1), (rested.Wins, rested.Losses));
    }

    [Fact]
    public void Months_in_season_order_skip_empty()
    {
        var games = new List<TeamGameRow>
        {
            G("2026-01-10", 100, 90),
            G("2025-12-10", 100, 90),
            G("2025-10-25", 100, 90),
            G("2026-04-10", 100, 90),
        };
        var rows = TeamSplits.Compute(games, Season(2, 5, 5));
        Assert.Equal(["October", "December", "January", "April"], rows.Where(r => r.Group == "Month").Select(r => r.Label));
    }

    [Fact]
    public void Empty_split_has_null_values()
    {
        var rows = TeamSplits.Compute([], []);
        Assert.DoesNotContain(rows, r => r.Group == "Month");
        Assert.Equal(8, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.Equal((0, 0), (r.Wins, r.Losses));
            Assert.Null(r.WinPct); Assert.Null(r.Pts); Assert.Null(r.OppPts); Assert.Null(r.Net);
        });
        Assert.Equal(["Location", "Location", "Opponent", "Opponent", "Margin", "Margin", "Rest", "Rest"], rows.Select(r => r.Group));
    }

    [Fact]
    public void Not_final_and_playoff_games_excluded()
    {
        var games = new List<TeamGameRow>
        {
            G("2025-11-01", 100, 90),
            G("2025-11-03", 0, 0, final: false),
            G("2025-11-05", 100, 90, type: "Playoffs"),
        };
        var rows = TeamSplits.Compute(games, Season(2, 5, 5));
        var home = Row(rows, "Location", "Home");
        Assert.Equal((1, 0), (home.Wins, home.Losses));
        Assert.Single(rows, r => r.Group == "Month");
    }

    [Fact]
    public void Months_ordered_by_date_across_bubble_season()
    {
        var games = new List<TeamGameRow>
        {
            G("2020-08-01", 100, 90), G("2020-07-30", 100, 90), G("2020-03-05", 100, 90), G("2019-10-25", 100, 90),
        };
        var rows = TeamSplits.Compute(games, Season(2, 5, 5));
        Assert.Equal(["October", "March", "July", "August"], rows.Where(r => r.Group == "Month").Select(r => r.Label));
    }

    [Fact]
    public void Opponent_missing_from_season_counts_as_under_500()
    {
        var rows = TeamSplits.Compute([G("2025-11-01", 100, 90, oppId: 77)], Season(2, 5, 5));
        Assert.Equal(0, Row(rows, "Opponent", "vs .500 or better").Wins);
        Assert.Equal(1, Row(rows, "Opponent", "vs under .500").Wins);
    }

    [Fact]
    public void Not_final_game_excluded_from_margin_and_opponent_splits()
    {
        var rows = TeamSplits.Compute([G("2025-11-01", 0, 0, final: false)], Season(2, 5, 5));
        Assert.All(rows, r => Assert.Equal(0, r.Wins + r.Losses));
    }
}
