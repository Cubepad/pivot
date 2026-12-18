namespace Pivot.Core.Sync;

/// <summary>Progress of a sync run. Done/Total count (season, season type) pairs. Error is set when that pair failed.</summary>
public record SyncProgress(string Season, string SeasonType, int Done, int Total, string? Error);
