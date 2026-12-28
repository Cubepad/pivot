using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Live;
using Pivot.Core.Players;

namespace Pivot.Core.Tests;

public class MainPositionsTests
{
    [Theory]
    [InlineData("F-G", "F", 8.0, 5.5, 1.3, "F")] // Scottie Barnes: a forward, and no guard
    [InlineData("F-G", "G", 8.0, 8.5, 0.5, "G")] // Luka Doncic
    [InlineData("G", "F", 5.0, 4.0, 0.3, "F")] // ESPN has the last word on guards and forwards
    [InlineData("F-C", "F", 13.0, 3.5, 3.9, "C")] // Victor Wembanyama
    [InlineData("F-C", "F", 8.9, 4.0, 0.5, "F")] // Julius Randle
    [InlineData("C-F", "C", 11.0, 3.6, 0.7, "C")]
    [InlineData("F", "C", 9.0, 1.0, 2.0, "C")]
    [InlineData("", "G", null, null, null, "G")]
    [InlineData("F-G", null, 6.5, 10.2, 0.4, "G")] // Magic Johnson
    [InlineData("F-G", null, 5.2, 4.7, 0.5, "G")] // Kobe Bryant
    [InlineData("F-G", null, 6.6, 5.3, 0.8, "F")] // Scottie Pippen
    [InlineData("G-F", null, 9.0, 2.0, 1.3, "F")] // Shawn Marion
    [InlineData("G-F", null, 4.4, 2.9, 0.4, "G")]
    [InlineData("C-F", null, 11.3, 3.2, 2.3, "C")] // Tim Duncan
    [InlineData("F-C", null, 11.0, 3.0, null, "F")] // from before blocks were counted
    [InlineData("G-F", null, null, null, null, "G")]
    [InlineData("G", null, null, null, null, "G")]
    [InlineData("", null, null, null, null, "")]
    [InlineData("X", null, null, null, null, "")]
    public void Everyone_has_one_position(string listed, string? espn, double? reb, double? ast, double? blk, string main) =>
        Assert.Equal(main, MainPositions.Of(listed, espn, new PositionRates(reb, ast, blk)));

    [Fact]
    public void Espns_answer_is_read_by_name()
    {
        static string Player(string name, string position) => $"{{\"athlete\":{{\"displayName\":\"{name}\",\"position\":{{\"abbreviation\":\"{position}\"}}}}}}";
        using var doc = JsonDocument.Parse("{\"athletes\":[" + string.Join(",", Player("Luka Doncic", "G"), Player("Jimmy Butler III", "SF"), Player("Two Same", "G"), Player("Two Same", "F"),
            Player("No Idea", "NA"), "{\"athlete\":{\"displayName\":\"Odd\"}}", "{}", "3") + "]}");
        var found = EspnPositions.Parse(doc.RootElement);
        Assert.Equal(["G", "F"], [found[EspnSummary.NameKey("Luka Dončić")], found[EspnSummary.NameKey("Jimmy Butler")]]);
        Assert.Equal(2, found.Count);
        using var none = JsonDocument.Parse("[]");
        Assert.Empty(EspnPositions.Parse(none.RootElement));
    }

    [Fact]
    public void Only_changes_are_told_and_a_name_counts_only_among_those_who_play()
    {
        using var db = new PivotDb("Data Source=:memory:");
        db.Migrate();
        db.UpsertPlayers([new(1, "Gary Payton", 1990, 2006), new(2, "Gary Payton II", 2016, 2026), new(3, "Big Man", 2020, 2026), new(4, "Out Injured", 2018, 2026), new(5, "Un Listed", 2026, 2026)]);
        db.SetPlayerPositions([(1, "G"), (2, "G"), (3, "F-C"), (4, "F-G")]);
        db.UpsertGames([new Game("A", "2026-27", "Regular Season", new(2026, 12, 1), 10, 20, 100, 90), new Game("P", "2025-26", "Playoffs", new(2026, 5, 1), 10, 20, 100, 90)]);
        db.UpsertPlayerGameLines([new("A", 3, 10, 36, 20, 12, 2, 1, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), new("P", 3, 10, 36, 20, 0, 2, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)]);
        db.SetMainPositions([(4, "F")]);
        var espn = new Dictionary<string, string> { [EspnSummary.NameKey("Gary Payton II")] = "F", [EspnSummary.NameKey("Big Man")] = "F" };

        var changes = MainPositions.Changes(db, espn, 2026);
        Assert.Equal([(1, "G"), (2, "F"), (3, "C")], changes.OrderBy(c => c.PlayerId)); // the injured player keeps theirs
        db.SetMainPositions(changes);
        Assert.Empty(MainPositions.Changes(db, espn, 2026));
        Assert.Empty(MainPositions.Changes(db, new Dictionary<string, string>(), 2026)); // ESPN out of reach changes nobody
    }
}
