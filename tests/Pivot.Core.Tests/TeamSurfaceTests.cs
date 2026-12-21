using Pivot.Core.Teams;
using Xunit;

namespace Pivot.Core.Tests;

public class TeamSurfaceTests
{
    const int Seattle = 1610612760;
    const int Boston = 1610612738;
    const int Lakers = 1610612747;

    static IEnumerable<(int Id, string Season)> AllTeams() =>
        Enumerable.Range(1610612737, 30).Select(id => (id, "2024-25")).Append((Seattle, "2005-06"));

    static Rgb Base(bool dark) => dark ? TeamSurface.DarkBase : TeamSurface.LightBase;
    static Rgb Text(bool dark) => dark ? Rgb.Parse("#FFFFFF") : Rgb.Parse("#000000");

    static double ContrastOf(Rgb colour, double alpha, bool dark) =>
        TeamColors.Contrast(Text(dark), TeamSurface.Blend(colour, alpha * (1 - TeamSurface.TintOpacity), Base(dark)));

    static IEnumerable<SurfaceSpec> Surfaces(bool dark)
    {
        foreach (var (id, season) in AllTeams())
        {
            yield return TeamSurface.ForTeam(id, season, dark);
            yield return TeamSurface.ForGame(Boston, id, season, dark);
            yield return TeamSurface.ForGame(id, Lakers, season, dark);
        }
    }

    [Fact]
    public void Every_team_surface_passes_contrast_in_both_themes()
    {
        foreach (var dark in new[] { true, false })
            foreach (var spec in Surfaces(dark))
            {
                foreach (var stop in spec.Stops)
                {
                    var c = ContrastOf(stop.Color, stop.Alpha, dark);
                    Assert.True(c >= 4.5, $"{stop.Color.ToHex()} alpha {stop.Alpha} dark={dark}: {c:0.00}");
                }
                foreach (var fallback in spec.Fallbacks)
                    Assert.True(TeamColors.Contrast(Text(dark), fallback) >= 4.5, $"{fallback.ToHex()} dark={dark}");
            }
    }

    [Fact]
    public void Team_surface_uses_visible_colour_from_top_left_to_seventy_percent()
    {
        foreach (var dark in new[] { true, false })
            foreach (var (id, season) in AllTeams())
            {
                var colour = TeamColors.Visible(id, season, Base(dark));
                var spec = TeamSurface.ForTeam(id, season, dark);
                Assert.Equal([0, 0.7], spec.Stops.Select(s => s.Offset).ToArray());
                Assert.All(spec.Stops, s => Assert.Equal(colour, s.Color));
                Assert.Equal(TeamSurface.EffectiveAlpha(colour, dark), spec.Stops[0].Alpha);
                Assert.Equal(0, spec.Stops[1].Alpha);
                Assert.Equal(Base(dark), spec.Tint);
                Assert.Equal(0.55, spec.TintOpacity);
            }
    }

    [Fact]
    public void Fallback_is_the_effective_blend()
    {
        foreach (var dark in new[] { true, false })
            foreach (var (id, season) in AllTeams())
            {
                var spec = TeamSurface.ForTeam(id, season, dark);
                var start = spec.Stops[0];
                var expected = TeamSurface.Blend(start.Color, start.Alpha * (1 - 0.55), Base(dark));
                Assert.Equal([expected], spec.Fallbacks.ToArray());
            }
    }

    [Fact]
    public void Game_surface_has_two_fallbacks_away_first()
    {
        foreach (var dark in new[] { true, false })
        {
            var (home, away) = TeamColors.ForGame(Boston, Lakers, "2024-25", Base(dark));
            var spec = TeamSurface.ForGame(Boston, Lakers, "2024-25", dark);

            Assert.Equal([0, 0.5, 0.5, 1], spec.Stops.Select(s => s.Offset).ToArray());
            Assert.Equal([away, away, home, home], spec.Stops.Select(s => s.Color).ToArray());
            Assert.Equal(TeamSurface.EffectiveAlpha(away, dark), spec.Stops[0].Alpha);
            Assert.Equal(0, spec.Stops[1].Alpha);
            Assert.Equal(0, spec.Stops[2].Alpha);
            Assert.Equal(TeamSurface.EffectiveAlpha(home, dark), spec.Stops[3].Alpha);

            Assert.Equal(2, spec.Fallbacks.Count);
            Assert.Equal(TeamSurface.Blend(away, spec.Stops[0].Alpha * 0.45, Base(dark)), spec.Fallbacks[0]);
            Assert.Equal(TeamSurface.Blend(home, spec.Stops[3].Alpha * 0.45, Base(dark)), spec.Fallbacks[1]);
        }
    }

    [Fact]
    public void Alpha_never_exceeds_start()
    {
        foreach (var dark in new[] { true, false })
            foreach (var spec in Surfaces(dark))
                Assert.All(spec.Stops, s => Assert.InRange(s.Alpha, 0, 0.45));
    }

    // The brief's Light_colour_lowers_alpha cannot hold with these constants: under a 0.55 tint the effective alpha is
    // at most 0.45 × 0.45 ≈ 0.20, and even the worst colours keep text well above 4.5:1 (white in dark ≈ 8.5:1,
    // black in light ≈ 11.8:1). The step-down is a guard for future constants; today it never moves.
    [Fact]
    public void Alpha_stays_at_start_even_for_extreme_colours()
    {
        foreach (var hex in new[] { "#FFFFFF", "#000000", "#F9A01B", "#FFC200" })
        {
            Assert.Equal(0.45, TeamSurface.EffectiveAlpha(Rgb.Parse(hex), dark: true));
            Assert.Equal(0.45, TeamSurface.EffectiveAlpha(Rgb.Parse(hex), dark: false));
        }
        Assert.True(ContrastOf(Rgb.Parse("#FFFFFF"), 0.45, dark: true) > 8);
        Assert.True(ContrastOf(Rgb.Parse("#000000"), 0.45, dark: false) > 11);
    }

    [Fact]
    public void Blend_is_linear_per_channel()
    {
        var bg = new Rgb(0, 100, 200);
        var over = new Rgb(100, 200, 0);
        Assert.Equal(bg, TeamSurface.Blend(over, 0, bg));
        Assert.Equal(over, TeamSurface.Blend(over, 1, bg));
        Assert.Equal(new Rgb(50, 150, 100), TeamSurface.Blend(over, 0.5, bg));
        Assert.Equal(new Rgb(25, 125, 150), TeamSurface.Blend(over, 0.25, bg));
    }
}
