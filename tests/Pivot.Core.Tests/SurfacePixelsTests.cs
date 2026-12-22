using Pivot.Core.Teams;
using Xunit;

namespace Pivot.Core.Tests;

public class SurfacePixelsTests
{
    const int Boston = 1610612738;
    const int Lakers = 1610612747;

    static (int R, int G, int B, int A) Pixel(byte[] p, int width, int x, int y)
    {
        var i = (y * width + x) * 4;
        return (p[i + 2], p[i + 1], p[i], p[i + 3]);
    }

    static void Near(Rgb expected, (int R, int G, int B, int A) actual)
    {
        Assert.InRange(actual.R, expected.R - 3, expected.R + 3);
        Assert.InRange(actual.G, expected.G - 3, expected.G + 3);
        Assert.InRange(actual.B, expected.B - 3, expected.B + 3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Game_runs_from_away_at_the_left_to_home_at_the_right(bool dark)
    {
        var spec = TeamSurface.ForGame(Boston, Lakers, "2024-25", dark);
        var p = SurfacePixels.Render(spec, 400, 20);
        Assert.Equal(400 * 20 * 4, p.Length);
        Near(TeamSurface.Blend(spec.Stops[0].Color, spec.Stops[0].Alpha * 0.45, spec.Tint), Pixel(p, 400, 0, 10));
        Near(TeamSurface.Blend(spec.Stops[^1].Color, spec.Stops[^1].Alpha * 0.45, spec.Tint), Pixel(p, 400, 399, 10));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Team_runs_from_its_colour_at_the_top_left_to_the_base_at_the_bottom_right(bool dark)
    {
        var spec = TeamSurface.ForTeam(Boston, "2024-25", dark);
        var p = SurfacePixels.Render(spec, 200, 100);
        Near(TeamSurface.Blend(spec.Stops[0].Color, spec.Stops[0].Alpha * 0.45, spec.Tint), Pixel(p, 200, 0, 0));
        Near(spec.Tint, Pixel(p, 200, 199, 99));
    }

    [Fact]
    public void Every_pixel_is_opaque_and_the_result_is_repeatable()
    {
        var spec = TeamSurface.ForGame(Boston, Lakers, "2024-25", dark: true);
        var p = SurfacePixels.Render(spec, 64, 36);
        for (var i = 3; i < p.Length; i += 4) Assert.Equal(255, p[i]);
        Assert.Equal(p, SurfacePixels.Render(spec, 64, 36));
    }

    [Fact]
    public void Grain_breaks_up_bands()
    {
        // Along one column of a left-to-right gradient the exact colour is constant: only the grain varies it.
        var p = SurfacePixels.Render(TeamSurface.ForGame(Boston, Lakers, "2024-25", dark: true), 100, 100);
        Assert.True(Enumerable.Range(0, 100).Select(y => Pixel(p, 100, 50, y).G).Distinct().Count() > 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void No_pixel_is_more_than_one_step_off_and_together_they_show_the_exact_colour(bool dark)
    {
        // A slow gradient over a wide page: rounded without grain, each colour would be a band several pixels wide.
        var spec = TeamSurface.ForGame(Boston, Lakers, "2024-25", dark);
        const int width = 1440, height = 400;
        var p = SurfacePixels.Render(spec, width, height);
        for (var x = 0; x < width; x += 7)
        {
            var greens = Enumerable.Range(0, height).Select(y => Pixel(p, width, x, y).G).ToList();
            Assert.InRange(greens.Max() - greens.Min(), 0, 1); // no speckle
            var around = SurfacePixels.At(spec, (x + 0.5) / width).G;
            Assert.InRange(greens.Average(), around - 0.12, around + 0.12); // no band
        }
    }

    [Fact]
    public void Text_stays_readable_on_every_pixel()
    {
        foreach (var dark in new[] { true, false })
            for (var id = 1610612737; id <= 1610612766; id++)
            {
                var text = Rgb.Parse(dark ? "#FFFFFF" : "#000000");
                var p = SurfacePixels.Render(TeamSurface.ForGame(id, Lakers, "2025-26", dark), 40, 4);
                for (var x = 0; x < 40; x++)
                {
                    var (r, g, b, _) = Pixel(p, 40, x, 2);
                    Assert.True(TeamColors.Contrast(text, new Rgb((byte)r, (byte)g, (byte)b)) >= 4.5, $"{id} dark={dark}");
                }
            }
    }
}
