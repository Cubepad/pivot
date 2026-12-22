using Pivot.Core.Data;

namespace Pivot.Core.Teams;

/// <summary>The user's favourite team ids in the order added.</summary>
public static class FavouriteTeams
{
    public const string SettingKey = "favourite_teams";

    public static IReadOnlyList<int> Load(PivotDb db) => IdListSetting.Load(db, SettingKey);

    /// <summary>Adds the team at the end (if absent) or removes it, stores the list and returns it.</summary>
    public static IReadOnlyList<int> Set(PivotDb db, int teamId, bool favourite) => IdListSetting.Set(db, SettingKey, teamId, favourite);
}
