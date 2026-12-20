using System.Globalization;
using Pivot.Core.Sync;

namespace Pivot.Core.Tests;

public class SyncTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);

    private static string Text(DateTimeOffset? last, TimeZoneInfo? zone = null) =>
        SyncText.LastUpdated(last, Now, zone ?? TimeZoneInfo.Utc, CultureInfo.InvariantCulture);

    [Fact]
    public void Same_day_shows_the_time() =>
        Assert.Equal("Last updated 09:41", Text(new DateTimeOffset(2026, 12, 20, 9, 41, 0, TimeSpan.Zero)));

    [Fact]
    public void Previous_day_says_yesterday() =>
        Assert.Equal("Last updated yesterday", Text(new DateTimeOffset(2026, 12, 19, 23, 59, 0, TimeSpan.Zero)));

    [Fact]
    public void Same_year_shows_day_and_month() =>
        Assert.Equal("Last updated 3 Nov", Text(new DateTimeOffset(2026, 11, 3, 8, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void Older_shows_the_year() =>
        Assert.Equal("Last updated 30 Dec 2025", Text(new DateTimeOffset(2025, 12, 30, 8, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void No_sync_recorded() => Assert.Equal("Not synced yet", Text(null));

    [Fact]
    public void Local_date_decides_not_utc_date()
    {
        var minus5 = TimeZoneInfo.CreateCustomTimeZone("UTC-5", TimeSpan.FromHours(-5), "UTC-5", "UTC-5");
        Assert.Equal("Last updated yesterday", Text(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero), minus5));
    }
}
