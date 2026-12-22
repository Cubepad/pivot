using Pivot.Core.Data;

namespace Pivot.Core.Players;

/// <summary>The user's favourite player ids in the order added.</summary>
public static class FavouritePlayers
{
    public const string SettingKey = "favourite_players";

    public static IReadOnlyList<int> Load(PivotDb db) => IdListSetting.Load(db, SettingKey);

    /// <summary>Adds the player at the end (if absent) or removes it, stores the list and returns it.</summary>
    public static IReadOnlyList<int> Set(PivotDb db, int playerId, bool favourite) => IdListSetting.Set(db, SettingKey, playerId, favourite);
}
