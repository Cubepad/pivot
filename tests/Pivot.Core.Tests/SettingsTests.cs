using System.Net;
using Pivot.Core.Data;
using Pivot.Core.Images;
using Pivot.Core.Search;
using Pivot.Core.StatSearch;
using Pivot.Core.Teams;
using Pivot.Core.ViewModels;

namespace Pivot.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"pivot-settings-{Guid.NewGuid():N}");
    private string DbPath => Path.Combine(_dir, "pivot.db");
    private string Images => Path.Combine(_dir, "images");
    private readonly Model _model = new();

    private sealed class Model : ILocalModel
    {
        public LocalModelState State { get; set; } = LocalModelState.Ready;
        public int Asked, Prepared;
        public void Prepare() => Prepared++;
        public Task<bool> SetUpAsync(CancellationToken ct) { State = LocalModelState.Ready; return Task.FromResult(true); }
        public Task<string?> AskAsync(string prompt, CancellationToken ct) { Asked++; return Task.FromResult<string?>("{}"); }
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    public SettingsTests()
    {
        Directory.CreateDirectory(_dir);
        using var db = Open();
        db.Migrate();
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private PivotDb Open() => new($"Data Source={DbPath};Pooling=False");

    private SettingsViewModel Create(AppSettings? settings = null) => new(settings ?? new AppSettings(Open),
        new ShellViewModel((_, _) => Task.CompletedTask, openDb: Open), Open, new ImageCache(new Offline(), Images), _model,
        () => new DateOnly(2026, 12, 21), DbPath);

    [Fact]
    public void The_popups_place_is_kept_and_reset()
    {
        var s = new AppSettings(Open);
        Assert.Equal(("Last", null), (s.PopupPlace, s.PopupLeftAt));
        Assert.True(s.CloseGames && s.NextGame);
        s.CloseGames = false;
        Assert.Equal((false, true), (new AppSettings(Open).CloseGames, new AppSettings(Open).NextGame));
        s.NextGame = false;
        var spot = new Pivot.Core.Layout.PopupSpot(0.25, 1, 960, 520);
        (s.PopupPlace, s.PopupLeftAt) = ("TopLeft", spot);
        var again = new AppSettings(Open);
        Assert.Equal(("TopLeft", spot), (again.PopupPlace, again.PopupLeftAt));
        Assert.False(again.CloseGames || again.NextGame);
        again.Reset();
        var reset = new AppSettings(Open);
        Assert.Equal(("Last", null), (reset.PopupPlace, reset.PopupLeftAt));
        Assert.True(reset.CloseGames && reset.NextGame);
    }

    [Fact]
    public void Choices_are_kept_and_reset()
    {
        var s = new AppSettings(Open);
        Assert.Equal(("System", "Home", 0), (s.Theme, s.StartPage, s.SyncEveryMinutes));
        Assert.True(s.TeamColours && s.Animations && s.GamePreviews && s.OnDeviceAi);

        (s.Theme, s.StartPage, s.SyncEveryMinutes) = ("Dark", "Games", 30);
        s.TeamColours = s.Animations = s.GamePreviews = s.OnDeviceAi = false;
        var again = new AppSettings(Open);
        Assert.Equal(("Dark", "Games", 30), (again.Theme, again.StartPage, again.SyncEveryMinutes));
        Assert.False(again.TeamColours || again.Animations || again.GamePreviews || again.OnDeviceAi);

        Assert.True(again.LiveScores && again.FetchResults && !again.FullBoxScores);
        again.LiveScores = again.FetchResults = false;
        Assert.Equal("Cards", again.RosterView);
        (again.FullBoxScores, again.StandingsView, again.RosterView) = (true, "League", "List");
        var third = new AppSettings(Open);
        Assert.Equal((false, false, true, "League", "List"), (third.LiveScores, third.FetchResults, third.FullBoxScores, third.StandingsView, third.RosterView));

        again.Reset();
        var reset = new AppSettings(Open);
        Assert.Equal(("System", "Home", 0), (reset.Theme, reset.StartPage, reset.SyncEveryMinutes));
        Assert.Equal((true, true, false, "East", "Cards"), (reset.LiveScores, reset.FetchResults, reset.FullBoxScores, reset.StandingsView, reset.RosterView));
        Assert.True(reset.TeamColours && reset.Animations && reset.GamePreviews && reset.OnDeviceAi);
    }

    [Fact]
    public void Unknown_stored_values_and_a_broken_database_give_the_defaults()
    {
        using (var db = Open())
        {
            db.SetSetting("app.theme", "Purple");
            db.SetSetting("app.start_page", "Nowhere");
            db.SetSetting("sync.every_minutes", "7");
        }
        foreach (var s in new[] { new AppSettings(Open), new AppSettings(() => throw new IOException()) })
        {
            Assert.Equal(("System", "Home", 0), (s.Theme, s.StartPage, s.SyncEveryMinutes));
            s.Theme = "Light"; // must not throw when it can't be saved
            Assert.Equal("Light", s.Theme);
        }
    }

    [Fact]
    public void The_colour_is_windows_own_until_another_is_picked()
    {
        var s = new AppSettings(Open);
        Assert.Equal("Windows", s.Colour);
        foreach (var colour in AppSettings.Colours.Reverse())
        {
            s.Colour = colour;
            Assert.Equal(colour, new AppSettings(Open).Colour);
        }

        s.Colour = "Pivot";
        s.Reset();
        Assert.Equal(("Windows", "Windows"), (s.Colour, new AppSettings(Open).Colour));

        using (var db = Open()) db.SetSetting("app.colour", "Beige");
        Assert.Equal("Windows", new AppSettings(Open).Colour);
    }

    [Fact]
    public async Task The_switch_hides_the_model()
    {
        var on = false;
        var m = new SwitchedModel(_model, () => on);
        m.Prepare();
        Assert.Equal(LocalModelState.Unavailable, m.State);
        Assert.Null(await m.AskAsync("", default));
        Assert.Equal((0, 0), (_model.Asked, _model.Prepared));
        on = true;
        m.Prepare();
        Assert.Equal(LocalModelState.Ready, m.State);
        Assert.Equal("{}", await m.AskAsync("", default));
        Assert.Equal((1, 1), (_model.Asked, _model.Prepared));
    }

    [Fact]
    public async Task Load_describes_what_is_stored_and_clearing_removes_only_that()
    {
        const int bos = 1610612738;
        using (var db = Open())
        {
            db.UpsertTeamSeasons([new(bos, "2026-27", "Boston", "Celtics", "BOS"), new(1610612747, "2026-27", "Los Angeles", "Lakers", "LAL")]);
            db.UpsertGames([new("A", "2003-04", "Regular Season", new(2003, 12, 1), bos, 1610612747, 90, 80),
                new("B", "2026-27", "Regular Season", new(2026, 12, 1), bos, 1610612747, 100, 99), new("C", "2026-27", "Regular Season", new(2027, 1, 1), bos, 1610612747, null, null)]);
            RecentSearches.Add(db, new(RecentKind.Player, "1", "", "Ann One", ""));
            FavouriteTeams.Set(db, bos, true);
        }
        Directory.CreateDirectory(Path.Combine(Images, "teams"));
        File.WriteAllBytes(Path.Combine(Images, "teams", "1.svg"), new byte[3000]);
        File.WriteAllText(Path.Combine(Images, "teams", "2.missing"), "x");
        File.WriteAllText(Path.Combine(Images, "keep.txt"), "not ours");

        var vm = Create();
        await vm.Load();
        Assert.Null(vm.Error);
        Assert.StartsWith("2 games, 2003-04 to 2026-27 \u00b7 ", vm.StatsText);
        Assert.Equal((true, "1 picture \u00b7 2 KB"), (vm.HasPictures, vm.PicturesText));
        Assert.Equal((true, LocalModelState.Ready), (vm.HasRecentSearches, vm.ModelState));

        await vm.ClearPictures();
        Assert.Equal((false, "None stored"), (vm.HasPictures, vm.PicturesText));
        Assert.Empty(Directory.GetFiles(Path.Combine(Images, "teams")));
        Assert.True(File.Exists(Path.Combine(Images, "keep.txt")));

        await vm.ClearRecentSearches();
        Assert.False(vm.HasRecentSearches);
        using (var db = Open()) Assert.Equal([bos], FavouriteTeams.Load(db)); // untouched
    }

    [Fact]
    public async Task Setting_the_model_up_updates_its_state()
    {
        _model.State = LocalModelState.NeedsSetup;
        var vm = Create();
        await vm.Load();
        Assert.Equal(LocalModelState.NeedsSetup, vm.ModelState);
        await vm.SetUpModel();
        Assert.Equal((LocalModelState.Ready, false), (vm.ModelState, vm.SettingUpModel));
    }

    [Theory]
    [InlineData(0, "0 KB")]
    [InlineData(100, "1 KB")]
    [InlineData(4_509_716, "4.3 MB")]
    [InlineData(89_128_960, "85 MB")]
    [InlineData(1_610_612_736, "1.5 GB")]
    public void Sizes_read_naturally(long bytes, string text) =>
        Assert.Equal(text.Replace(".", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator), SettingsViewModel.Size(bytes));
}
