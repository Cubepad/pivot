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
}
