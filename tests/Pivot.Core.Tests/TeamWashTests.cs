using Pivot.Core.Teams;
using Xunit;

namespace Pivot.Core.Tests;

public class TeamWashTests
{
    const int Seattle = 1610612760;

    static IEnumerable<(int Id, string Season)> AllTeams() =>
        Enumerable.Range(1610612737, 30).Select(id => (id, "2024-25")).Append((Seattle, "2005-06"));

    [Fact]
    public void Every_team_keeps_text_readable_in_both_themes()
    {
        foreach (var dark in new[] { true, false })
        {
            var background = dark ? TeamWash.DarkBackground : TeamWash.LightBackground;
            var text = dark ? Rgb.Parse("#FFFFFF") : Rgb.Parse("#000000");
            foreach (var (id, season) in AllTeams())
            {
                var stop = TeamWash.ForTeam(id, season, dark)[0];
                Assert.Equal(TeamColors.Visible(id, season, background), stop.Color);
                var blended = TeamWash.Blend(stop.Color, stop.Alpha, background);
                var contrast = TeamColors.Contrast(text, blended);
                Assert.True(contrast >= 4.5, $"{id} {season} dark={dark}: alpha {stop.Alpha} gives {contrast:0.00}");
                Assert.InRange(stop.Alpha, 0, dark ? 0.16 : 0.10);
            }
        }
    }

    [Fact]
    public void Game_washes_keep_text_readable_for_every_pairing_with_boston()
    {
        foreach (var dark in new[] { true, false })
        {
            var background = dark ? TeamWash.DarkBackground : TeamWash.LightBackground;
            var text = dark ? Rgb.Parse("#FFFFFF") : Rgb.Parse("#000000");
            foreach (var (id, season) in AllTeams())
                foreach (var stop in TeamWash.ForGame(1610612738, id, season, dark))
                    Assert.True(TeamColors.Contrast(text, TeamWash.Blend(stop.Color, stop.Alpha, background)) >= 4.5);
        }
    }

    [Fact]
    public void Alpha_is_the_theme_maximum_when_contrast_allows()
    {
        var boston = TeamColors.Visible(1610612738, "2024-25", TeamWash.DarkBackground);
        Assert.Equal(0.16, TeamWash.Alpha(boston, dark: true));
        boston = TeamColors.Visible(1610612738, "2024-25", TeamWash.LightBackground);
        Assert.Equal(0.10, TeamWash.Alpha(boston, dark: false));
    }

    [Fact]
    public void Team_wash_has_two_stops_fading_out_at_sixty_percent()
    {
        var stops = TeamWash.ForTeam(1610612738, "2024-25", dark: true);
        Assert.Equal(2, stops.Count);
        Assert.Equal(0, stops[0].Offset);
        Assert.Equal(0.6, stops[1].Offset);
        Assert.Equal(0, stops[1].Alpha);
        Assert.Equal(stops[0].Color, stops[1].Color);
    }

    [Fact]
    public void Game_wash_runs_away_left_home_right()
    {
        foreach (var dark in new[] { true, false })
        {
            var background = dark ? TeamWash.DarkBackground : TeamWash.LightBackground;
            var (home, away) = TeamColors.ForGame(1610612738, 1610612747, "2024-25", background);
            var stops = TeamWash.ForGame(1610612738, 1610612747, "2024-25", dark);
            Assert.Equal([0, 0.45, 0.55, 1], stops.Select(s => s.Offset).ToArray());
            Assert.Equal([away, away, home, home], stops.Select(s => s.Color).ToArray());
            Assert.True(stops[0].Alpha > 0 && stops[3].Alpha > 0);
            Assert.Equal(0, stops[1].Alpha);
            Assert.Equal(0, stops[2].Alpha);
        }
    }

    [Fact]
    public void Blend_is_linear_per_channel()
    {
        var bg = new Rgb(0, 100, 200);
        var over = new Rgb(100, 200, 0);
        Assert.Equal(bg, TeamWash.Blend(over, 0, bg));
        Assert.Equal(over, TeamWash.Blend(over, 1, bg));
        Assert.Equal(new Rgb(50, 150, 100), TeamWash.Blend(over, 0.5, bg));
        Assert.Equal(new Rgb(25, 125, 150), TeamWash.Blend(over, 0.25, bg));
    }

    [Fact]
    public void Sample_teams_use_their_visible_colour_at_full_alpha()
    {
        (int Id, string Dark, string Light)[] expected =
        [
            (1610612738, "#007A33", "#007A33"), // BOS
            (1610612751, "#FFFFFF", "#000000"), // BKN
            (1610612759, "#C4CED4", "#000000"), // SAS
            (1610612747, "#552583", "#552583"), // LAL
        ];
        foreach (var (id, darkHex, lightHex) in expected)
        {
            var dark = TeamWash.ForTeam(id, "2024-25", dark: true)[0];
            Assert.Equal(darkHex, dark.Color.ToHex());
            Assert.Equal(0.16, dark.Alpha);
            var light = TeamWash.ForTeam(id, "2024-25", dark: false)[0];
            Assert.Equal(lightHex, light.Color.ToHex());
            Assert.Equal(0.10, light.Alpha);
        }
    }
}
