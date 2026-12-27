using Pivot.Core.Games;
using Pivot.Core.Shots;

namespace Pivot.Core.Tests;

public class PlayShotsTests
{
    private static GamePlay Play(string text, bool scored = false, int left = 100, int period = 2, params int[] players) => new(period, left, 1, text, scored, 0, 0, players);

    private static Shot At(int player, short x, bool made = false, short clock = 100, byte period = 2) => new(player, 1, x, 50, made, false, ShotZone.MidRange, period, clock);

    [Theory]
    [InlineData("Tatum makes 4' driving layup (White assist)", true)]
    [InlineData("Tatum misses 25' 3PT jump shot", true)]
    [InlineData("Victor Wembanyama blocks Ja Morant 's 5-foot layup", true)]
    [InlineData("Tatum makes free throw 1 of 2", false)]
    [InlineData("Tatum block", false)]
    [InlineData("Lakers miss a heave", false)]
    [InlineData("Tatum defensive rebound", false)]
    public void Only_field_goal_tries_are_shots(string text, bool shot) => Assert.Equal(shot, PlayShots.IsShot(Play(text, players: 5)));

    [Fact]
    public void A_play_finds_its_player_at_its_time()
    {
        Shot[] shots = [At(5, 1, clock: 300), At(5, 2, made: true), At(6, 3), At(5, 4, period: 3), At(5, 5, clock: 99), At(5, 6)];
        var play = Play("Tatum misses 9' jump shot", players: 5);
        Assert.Equal(6, PlayShots.Find(shots, [play], play)!.Value.X);
        Assert.Equal(5, PlayShots.Find(shots[..5], [play], play)!.Value.X); // the clock a second apart
        Assert.Null(PlayShots.Find(shots[..4], [play], play));
        Assert.Null(PlayShots.Find(shots, [play], Play("Tatum defensive rebound", players: 5)));
    }

    [Fact]
    public void Two_misses_in_the_same_second_find_one_each()
    {
        GamePlay[] plays = [Play("Tatum misses tip layup", players: 5), Play("Tatum offensive rebound", players: 5), Play("Tatum misses tip layup", players: 5)];
        Shot[] shots = [At(5, 1), At(5, 2)];
        Assert.Equal((1, 2), (PlayShots.Find(shots, plays, plays[0])!.Value.X, PlayShots.Find(shots, plays, plays[2])!.Value.X));
    }

    [Fact]
    public void A_blocked_shot_finds_the_shooter_wherever_they_are_listed()
    {
        var play = Play("Victor Wembanyama blocks Ja Morant 's 5-foot layup", players: [9, 5]);
        Assert.Equal(5, PlayShots.Find([At(5, 1)], [play], play)!.Value.PlayerId);
    }
}
