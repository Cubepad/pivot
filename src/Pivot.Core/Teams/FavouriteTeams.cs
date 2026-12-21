using System.Text.Json;
using System.Text.Json.Serialization;
using Pivot.Core.Data;

namespace Pivot.Core.Teams;

[JsonSerializable(typeof(List<int>))]
internal sealed partial class FavouriteTeamsJsonContext : JsonSerializerContext;

/// <summary>The user's favourite team ids in the order added, kept as a JSON array in the settings table.</summary>
public static class FavouriteTeams
{
    public const string SettingKey = "favourite_teams";

    /// <summary>The stored ids. Anything unreadable reads as empty; duplicates and ids below 1 are dropped.</summary>
    public static IReadOnlyList<int> Load(PivotDb db)
    {
        var json = db.GetSetting(SettingKey);
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<int>();
        try
        {
            var list = JsonSerializer.Deserialize(json, FavouriteTeamsJsonContext.Default.ListInt32);
            return list?.Where(id => id > 0).Distinct().ToList() ?? (IReadOnlyList<int>)Array.Empty<int>();
        }
        catch (JsonException)
        {
            return Array.Empty<int>();
        }
    }

    /// <summary>Adds the team at the end (if absent) or removes it, stores the list and returns it.</summary>
    public static IReadOnlyList<int> Set(PivotDb db, int teamId, bool favourite)
    {
        var list = Load(db).ToList();
        if (favourite) { if (!list.Contains(teamId)) list.Add(teamId); }
        else list.Remove(teamId);
        db.SetSetting(SettingKey, JsonSerializer.Serialize(list, FavouriteTeamsJsonContext.Default.ListInt32));
        return list;
    }
}
