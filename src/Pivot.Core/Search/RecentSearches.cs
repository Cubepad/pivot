using System.Text.Json;
using System.Text.Json.Serialization;
using Pivot.Core.Data;

namespace Pivot.Core.Search;

public enum RecentKind { Team, Game, Day, Player }

/// <summary>A chosen search result. Id is the team id, game id, yyyy-MM-dd date or player id; Season is set for teams only.</summary>
public sealed record RecentSearch(RecentKind Kind, string Id, string Season, string Text, string Detail);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<RecentSearch>))]
internal sealed partial class RecentSearchesJsonContext : JsonSerializerContext;

/// <summary>The last few chosen search results, newest first, kept as JSON in the settings table.</summary>
public static class RecentSearches
{
    public const int Max = 8;
    public const string SettingKey = "recent_searches";

    public static IReadOnlyList<RecentSearch> Load(PivotDb db)
    {
        var json = db.GetSetting(SettingKey);
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<RecentSearch>();
        try
        {
            var list = JsonSerializer.Deserialize(json, RecentSearchesJsonContext.Default.ListRecentSearch);
            return list?.Where(r => r is not null && r.Id is not null).Take(Max).ToList()
                   ?? (IReadOnlyList<RecentSearch>)Array.Empty<RecentSearch>();
        }
        catch (JsonException)
        {
            return Array.Empty<RecentSearch>();
        }
    }

    public static void Clear(PivotDb db) => db.SetSetting(SettingKey, "");

    public static IReadOnlyList<RecentSearch> Add(PivotDb db, RecentSearch item)
    {
        var list = Load(db).Where(r => !(r.Kind == item.Kind && r.Id == item.Id && r.Season == item.Season)).ToList();
        list.Insert(0, item);
        if (list.Count > Max) list.RemoveRange(Max, list.Count - Max);
        db.SetSetting(SettingKey, JsonSerializer.Serialize(list, RecentSearchesJsonContext.Default.ListRecentSearch));
        return list;
    }
}
