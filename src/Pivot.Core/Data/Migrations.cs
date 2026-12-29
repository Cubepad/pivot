using System.Reflection;

namespace Pivot.Core.Data;

internal static class Migrations
{
    /// <summary>The step that adds the performance score table.</summary>
    public const int ScoreSeasons = 10;

    /// <summary>The latest step after which every season's scores are worked out again.</summary>
    public const int ScoreFormula = 22;

    // Steps after version 1 (Schema.sql). Each is an embedded SQL resource under Data/Migrations.
    public static readonly (int Version, string ResourceName)[] All =
    {
        (2, "002_players_compare.sql"),
        (3, "003_games.sql"),
        (4, "004_compare_seasons.sql"),
        (5, "005_game_schedule.sql"),
        (6, "006_game_labels.sql"),
        (7, "007_neutral_games.sql"),
        (8, "008_arenas.sql"),
        (9, "009_saved_games.sql"),
        (ScoreSeasons, "010_score_seasons.sql"),
        (11, "011_score_formula.sql"),
        (12, "012_score_impact.sql"),
        (13, "013_player_positions.sql"),
        (14, "014_unrecorded_stats.sql"),
        (15, "015_awards_draft.sql"),
        (16, "016_shots.sql"),
        (17, "017_award_dates.sql"),
        (18, "018_team_shots.sql"),
        (19, "019_quarters.sql"),
        (20, "020_plays.sql"),
        (21, "021_score_formula.sql"),
        (ScoreFormula, "022_exact_minutes.sql"),
        (23, "023_main_positions.sql"),
        (24, "024_season_feeds.sql"),
    };

    public const string ResourcePrefix = "Pivot.Core.Data.Migrations.";

    public static string ReadResource(string fullName)
    {
        var asm = typeof(Migrations).Assembly;
        using var stream = asm.GetManifestResourceStream(fullName)
            ?? throw new InvalidOperationException($"Embedded resource not found: {fullName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static IReadOnlyList<(int Version, string Sql)> Load() =>
        All.Select(m => (m.Version, ReadResource(ResourcePrefix + m.ResourceName))).ToList();
}
