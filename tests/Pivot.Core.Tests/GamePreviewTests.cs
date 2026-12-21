using Pivot.Core.Data;
using Pivot.Core.Games;

namespace Pivot.Core.Tests;

public class GamePreviewTests
{
    private static BoxLine L(int player, string name, int team, double min, int pts, int reb, int ast) =>
        new(new PlayerGameLine("G", player, team, min, pts, reb, 0, reb, ast, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), name);

    [Fact]
    public void Top_orders_by_points_then_rebounds_plus_assists_then_name()
    {
        BoxLine[] box = [L(1, "Zed", 1, 30, 20, 5, 5), L(2, "Amy", 1, 30, 20, 5, 5), L(3, "Bob", 1, 30, 20, 9, 5),
            L(4, "Top", 1, 30, 31, 0, 0), L(5, "Out", 1, 0, 99, 0, 0), L(6, "Other", 2, 30, 50, 0, 0)];
        Assert.Equal([4, 3, 2], GameLeaders.Top(box, 1, 3).Select(p => p.PlayerId));
        Assert.Equal(new TopPlayer(6, "Other", 2, 50, 0, 0), Assert.Single(GameLeaders.Top(box, 2, 3)));
        Assert.Empty(GameLeaders.Top([], 1, 3));
    }

    [Fact]
    public void A_preview_without_a_stored_flow_still_has_the_top_scorers()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertGames([new Game("G", "2024-25", "Regular Season", new DateOnly(2025, 1, 1), 2, 1, 100, 90)]);
        db.UpsertPlayers([new Player(4, "Top", 2015, 2025), new Player(6, "Other", 2015, 2025)]);
        db.UpsertPlayerGameLines([L(4, "", 1, 30, 31, 2, 3).Line, L(6, "", 2, 30, 50, 4, 5).Line]);

        var p = GamePreviews.Load(db, "G", awayTeamId: 1, homeTeamId: 2);
        Assert.Null(p.Flow);
        Assert.Null(p.Summary);
        Assert.Equal(("Top", "Other"), (p.Away!.Name, p.Home!.Name));

        db.SaveFlowJson("G", GameFlowJson.Serialize(new GameFlow([new ScorePoint(1, 0, "12:00", 0, 0), new ScorePoint(1, 30, "11:30", 2, 0)], 4)), DateTimeOffset.UtcNow);
        p = GamePreviews.Load(db, "G", 1, 2);
        Assert.Equal(4, p.Summary!.LineScore.PeriodLabels.Count);
    }

    [Fact]
    public void An_unknown_game_gives_an_empty_preview()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        Assert.Equal(GamePreview.Empty, GamePreviews.Load(db, "nope", 1, 2));
    }
}
