using Pivot.Core.Data;
using Pivot.Core.Teams;

namespace Pivot.Core.Tests;

public sealed class FavouriteTeamsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-fav-{Guid.NewGuid():N}.db");
    private readonly PivotDb _db;

    public FavouriteTeamsTests()
    {
        _db = new PivotDb($"Data Source={_path};Pooling=False");
        _db.Migrate();
    }

    public void Dispose()
    {
        _db.Dispose();
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    [Fact]
    public void Empty_when_unset() => Assert.Empty(FavouriteTeams.Load(_db));

    [Fact]
    public void Set_true_appends_in_order_added()
    {
        FavouriteTeams.Set(_db, 3, true);
        FavouriteTeams.Set(_db, 1, true);
        var list = FavouriteTeams.Set(_db, 2, true);
        Assert.Equal(new[] { 3, 1, 2 }, list);
        Assert.Equal(new[] { 3, 1, 2 }, FavouriteTeams.Load(_db));
    }

    [Fact]
    public void Set_true_twice_keeps_one()
    {
        FavouriteTeams.Set(_db, 5, true);
        Assert.Equal(new[] { 5 }, FavouriteTeams.Set(_db, 5, true));
    }

    [Fact]
    public void Set_false_removes()
    {
        foreach (var id in new[] { 3, 1, 2 }) FavouriteTeams.Set(_db, id, true);
        Assert.Equal(new[] { 3, 2 }, FavouriteTeams.Set(_db, 1, false));
        Assert.Equal(new[] { 3, 2 }, FavouriteTeams.Load(_db));
    }

    [Theory]
    [InlineData("oops")]
    [InlineData("{}")]
    [InlineData("[\"a\"]")]
    [InlineData("[1.5]")]
    public void Bad_json_reads_as_empty(string value)
    {
        _db.SetSetting(FavouriteTeams.SettingKey, value);
        Assert.Empty(FavouriteTeams.Load(_db));
    }

    [Fact]
    public void Duplicates_and_non_positive_ids_are_dropped()
    {
        _db.SetSetting(FavouriteTeams.SettingKey, "[4,4,0,-2,7]");
        Assert.Equal(new[] { 4, 7 }, FavouriteTeams.Load(_db));
    }

    [Fact]
    public void Set_after_bad_json_starts_fresh()
    {
        _db.SetSetting(FavouriteTeams.SettingKey, "oops");
        Assert.Equal(new[] { 9 }, FavouriteTeams.Set(_db, 9, true));
    }
}
