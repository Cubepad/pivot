using Pivot.Core.Teams;

namespace Pivot.Core.Tests;

public class CompareColorsTests
{
    private const int Bos = 1610612738, Chi = 1610612741, Hou = 1610612745, Tor = 1610612761, Lal = 1610612747, Okc = 1610612760;

    private static IReadOnlyList<Rgb> For(bool dark, params (int, string)[] teams) => CompareColors.For(teams, dark);

    [Fact]
    public void Players_get_their_teams_colour_of_that_season()
    {
        Assert.Equal([TeamColors.For(Bos, "2025-26").Primary, TeamColors.For(Chi, "2025-26").Primary], For(false, (Bos, "2025-26"), (Chi, "2025-26")));
        Assert.NotEqual(For(false, (Okc, "2006-07"))[0], For(false, (Okc, "2012-13"))[0]); // Seattle's green, then Oklahoma City's blue
    }

    [Fact]
    public void Every_colour_shows_on_the_card_and_none_is_mistaken_for_another()
    {
        var all = Enumerable.Range(1610612737, 30).ToList();
        foreach (var dark in new[] { true, false })
        {
            var ground = Rgb.Parse(dark ? "2B2B2B" : "FBFBFB");
            foreach (var a in all)
                foreach (var b in all)
                {
                    var pair = For(dark, (a, "2026-27"), (b, "2026-27"));
                    Assert.All(pair, c => Assert.True(TeamColors.Contrast(c, ground) >= 3, $"{a} {b} {c.ToHex()}"));
                    Assert.True(CompareColors.Distance(pair[0], pair[1]) >= 200, $"{a} {b} dark {dark}: {pair[0].ToHex()} {pair[1].ToHex()}");
                }
        }
    }

    [Fact]
    public void Four_players_from_red_teams_or_one_team_still_differ()
    {
        foreach (var dark in new[] { true, false })
            foreach (var teams in new[] { new[] { Chi, Hou, Tor, 1610612737 }, [Lal, Lal, Lal, Lal], [0, 0, 0, 0] })
            {
                var c = For(dark, teams.Select(t => (t, "2026-27")).ToArray());
                for (var i = 0; i < 4; i++)
                    for (var j = 0; j < i; j++) Assert.True(CompareColors.Distance(c[i], c[j]) > 90, $"{c[i].ToHex()} {c[j].ToHex()}");
            }
    }
}
