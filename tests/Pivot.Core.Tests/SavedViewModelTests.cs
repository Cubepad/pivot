using Pivot.Core.Data;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class SavedViewModelTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pivot-saved-{Guid.NewGuid():N}.db");
    private readonly string _cs;

    public SavedViewModelTests()
    {
        _cs = $"Data Source={_path};Pooling=False";
        using var db = Open();
        db.Migrate();
        db.UpsertPlayers(new[] { new Player(1, "Ann One", 2000, 2020), new Player(2, "Bob Two", 2000, 2020) });
    }

    public void Dispose()
    {
        try { File.Delete(_path); } catch { }
    }

    private PivotDb Open() => new(_cs);

    [Fact]
    public void Saved_list_newest_first_and_delete()
    {
        long older, newer;
        using (var db = Open())
        {
            older = db.SaveComparison("Old one", new[] { 2, 1 }, new[] { "2024-25", "2024-25" }, "Career", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
            newer = db.SaveComparison("New one", new[] { 1, 99, 2 }, new[] { "2024-25", "2024-25", "2024-25" }, "Season", new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        }
        var vm = new SavedViewModel(Open);
        vm.Load();
        Assert.Equal(new[] { newer, older }, vm.Items.Select(i => i.Id));
        Assert.Equal("Ann One, Bob Two", vm.Items[0].PlayersText);
        Assert.Equal("Bob Two, Ann One", vm.Items[1].PlayersText);
        Assert.Equal("Career", vm.Items[1].Mode);

        vm.Delete(newer);
        Assert.Equal(new[] { older }, vm.Items.Select(i => i.Id));
    }
}
