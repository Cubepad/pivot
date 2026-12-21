using Pivot.Core.Teams;

namespace Pivot.Core.Tests;

public class TeamBandTests
{
    [Fact]
    public void Every_team_band_keeps_text_readable()
    {
        for (var id = 1610612737; id <= 1610612766; id++)
        {
            foreach (var dark in new[] { true, false })
            {
                var background = dark ? TeamSurface.DarkBase : TeamSurface.LightBase;
                var text = dark ? Rgb.Parse("#FFFFFF") : Rgb.Parse("#000000");
                var fill = TeamBand.Fill(TeamColors.Visible(id, "2024-25", background), dark);
                Assert.True(TeamColors.Contrast(text, fill) >= 4.5, $"team {id}, dark={dark}: {fill.ToHex()}");
            }
        }
    }

    [Fact]
    public void Band_is_tinted()
    {
        var boston = TeamColors.Visible(1610612738, "2024-25", TeamSurface.DarkBase);
        Assert.NotEqual(TeamSurface.DarkBase, TeamBand.Fill(boston, dark: true));
    }

    [Fact]
    public void Starts_at_030_when_that_already_passes()
    {
        var grey = Rgb.Parse("#808080");
        Assert.Equal(TeamSurface.Blend(grey, 0.30, TeamSurface.DarkBase), TeamBand.Fill(grey, dark: true));
    }
}
