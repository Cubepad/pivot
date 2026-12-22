using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pivot.Core.Data;

[JsonSerializable(typeof(List<int>))]
internal sealed partial class IdListJsonContext : JsonSerializerContext;

/// <summary>A list of ids in the order added, kept as a JSON array in the settings table.</summary>
internal static class IdListSetting
{
    /// <summary>The stored ids. Anything unreadable reads as empty; duplicates and ids below 1 are dropped.</summary>
    public static IReadOnlyList<int> Load(PivotDb db, string key)
    {
        var json = db.GetSetting(key);
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<int>();
        try
        {
            var list = JsonSerializer.Deserialize(json, IdListJsonContext.Default.ListInt32);
            return list?.Where(id => id > 0).Distinct().ToList() ?? (IReadOnlyList<int>)Array.Empty<int>();
        }
        catch (JsonException)
        {
            return Array.Empty<int>();
        }
    }

    /// <summary>Adds the id at the end (if absent) or removes it, stores the list and returns it.</summary>
    public static IReadOnlyList<int> Set(PivotDb db, string key, int id, bool included)
    {
        var list = Load(db, key).ToList();
        if (included) { if (!list.Contains(id)) list.Add(id); }
        else list.Remove(id);
        db.SetSetting(key, JsonSerializer.Serialize(list, IdListJsonContext.Default.ListInt32));
        return list;
    }
}
