using Pivot.Core.Teams;

namespace Pivot.Core.Tests;

public class TeamColorsTests
{
    static readonly Rgb Light = Rgb.Parse("#FBFBFB");
    static readonly Rgb Dark = Rgb.Parse("#202020");

    static double Distance(Rgb a, Rgb b)
    {
        double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    [Fact]
    public void All_thirty_teams_have_colours()
    {
        var unknown = TeamColors.For(1, "2024-25");
        Assert.Equal((Rgb.Parse("#808080"), Rgb.Parse("#C0C0C0")), unknown);
        for (var id = 1610612737; id <= 1610612766; id++)
            Assert.NotEqual(unknown, TeamColors.For(id, "2024-25"));
    }

    [Fact]
    public void Seattle_override_through_2007_08()
    {
        Assert.Equal(Rgb.Parse("#00653A"), TeamColors.For(1610612760, "2007-08").Primary);
        Assert.Equal(Rgb.Parse("#FFC200"), TeamColors.For(1610612760, "2007-08").Secondary);
        Assert.Equal(Rgb.Parse("#007AC1"), TeamColors.For(1610612760, "2008-09").Primary);
    }

    [Theory]
    [InlineData("1996-97", "#753BBD")]
    [InlineData("2009-10", "#753BBD")]
    [InlineData("2010-11", "#002B5C")]
    [InlineData("2021-22", "#002B5C")]
    [InlineData("2022-23", "#FFF21F")]
    [InlineData("2024-25", "#FFF21F")]
    [InlineData("2025-26", "#5B2B82")]
    [InlineData("2026-27", "#5B2B82")]
    [InlineData("", "#5B2B82")]
    public void Jazz_colours_follow_the_season(string season, string primary) =>
        Assert.Equal(Rgb.Parse(primary), TeamColors.For(1610612762, season).Primary);

    [Fact]
    public void Jazz_show_purple_on_both_themes_today()
    {
        foreach (var background in new[] { TeamSurface.DarkBase, TeamSurface.LightBase })
            Assert.Equal(Rgb.Parse("#5B2B82"), TeamColors.Visible(1610612762, "2026-27", background));
    }

    [Fact]
    public void Black_team_switches_to_secondary_on_dark()
    {
        var (_, away) = TeamColors.ForGame(1610612752, 1610612751, "2024-25", Dark);
        Assert.Equal(Rgb.Parse("#FFFFFF"), away);
    }

    [Fact]
    public void Similar_blues_switch_away_to_secondary()
    {
        // DEN #0E2240 vs MIN #0C2340 are nearly identical.
        var (home, away) = TeamColors.ForGame(1610612743, 1610612750, "2024-25", Light);
        Assert.Equal(Rgb.Parse("#0E2240"), home);
        Assert.NotEqual(Rgb.Parse("#0C2340"), away);
        Assert.True(Distance(home, away) >= 80);
    }

    [Fact]
    public void Dal_vs_min_are_already_distinguishable()
    {
        // #00538C vs #0C2340 are ~90.7 apart, so no switch happens.
        var (home, away) = TeamColors.ForGame(1610612742, 1610612750, "2024-25", Light);
        Assert.Equal(Rgb.Parse("#00538C"), home);
        Assert.Equal(Rgb.Parse("#0C2340"), away);
    }

    [Fact]
    public void Contrast_matches_known_values()
    {
        var black = Rgb.Parse("#000000");
        var white = Rgb.Parse("#FFFFFF");
        Assert.Equal(21, TeamColors.Contrast(black, white), 0.01);
        Assert.Equal(21, TeamColors.Contrast(white, black), 0.01);
        Assert.Equal(1, TeamColors.Contrast(white, white), 0.001);
    }

    [Fact]
    public void Rgb_parse_and_hex()
    {
        Assert.Equal(new Rgb(0xAB, 0xCD, 0xEF), Rgb.Parse("abcdef"));
        Assert.Equal("#ABCDEF", Rgb.Parse("#abcdef").ToHex());
        Assert.Throws<FormatException>(() => Rgb.Parse("#12345"));
        Assert.Throws<FormatException>(() => Rgb.Parse("#GGGGGG"));
    }

    [Fact]
    public void Every_pairing_is_visible_and_distinct()
    {
        var ids = Enumerable.Range(1610612737, 30).ToList();
        foreach (var bg in new[] { Light, Dark })
            foreach (var season in new[] { "2024-25", "2005-06" })
                foreach (var h in ids)
                    foreach (var a in ids.Where(a => a != h))
                    {
                        var (home, away) = TeamColors.ForGame(h, a, season, bg);
                        var tag = $"{h} vs {a} {season} on {bg.ToHex()}";
                        Assert.True(TeamColors.Contrast(home, bg) >= 1.5, "home contrast " + tag);
                        Assert.True(TeamColors.Contrast(away, bg) >= 1.5, "away contrast " + tag);
                        Assert.True(Distance(home, away) >= 80, "distance " + tag);
                    }
    }

    [Fact]
    public void Identical_reds_on_dark_are_distinct()
    {
        var (home, away) = TeamColors.ForGame(1610612741, 1610612761, "2024-25", Dark); // CHI vs TOR
        Assert.True(Distance(home, away) >= 80);
        Assert.True(TeamColors.Contrast(away, Dark) >= 1.5);
    }

    [Fact]
    public void Black_vs_black_on_light_are_distinct()
    {
        var (home, away) = TeamColors.ForGame(1610612759, 1610612751, "2024-25", Light); // SAS vs BKN
        Assert.True(Distance(home, away) >= 80);
    }

    [Fact]
    public void Away_switches_to_its_visible_secondary_when_primaries_clash()
    {
        // HOU (#CE1141) at home vs CHI (#CE1141) away on light: the same red, and CHI's secondary (black) is
        // visible on light, so away switches to it (step 2) rather than to a neutral.
        var (home, away) = TeamColors.ForGame(1610612745, 1610612741, "2024-25", Light);
        Assert.Equal(Rgb.Parse("#000000"), away);
        Assert.True(Distance(home, away) >= 80);
    }

    [Fact]
    public void Away_switch_rejected_when_other_colour_is_invisible()
    {
        // The same HOU vs CHI clash on dark: CHI's secondary (black) is invisible there, so that switch is rejected
        // and the later steps (home's other colour, then a neutral) settle it.
        var (home, away) = TeamColors.ForGame(1610612745, 1610612741, "2024-25", Dark);
        Assert.NotEqual(Rgb.Parse("#000000"), away);
        Assert.True(TeamColors.Contrast(away, Dark) >= 1.5);
        Assert.True(Distance(home, away) >= 80);
    }
}
