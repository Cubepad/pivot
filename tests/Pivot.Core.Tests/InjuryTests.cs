using System.Globalization;
using System.Text.Json;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Injuries;
using Pivot.Core.Live;

namespace Pivot.Core.Tests;

/// <summary>ESPN's injury list, and the page of a game that hasn't started.</summary>
public sealed class InjuryTests : IDisposable
{
    private const int Bos = 1610612738, Lal = 1610612747;
    private static readonly CultureInfo Gb = CultureInfo.GetCultureInfo("en-GB");
    private static readonly DateOnly Today = new(2026, 12, 28);

    private sealed class MovingTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"pivot-injuries-{Guid.NewGuid():N}.db");
    private readonly MovingTime _clock = new();
    private IReadOnlyList<Injury> _listed = [Hurt("Jaylen Brown", Bos)];
    private Exception? _fails;
    private bool _enabled = true;
    private int _asked;

    public InjuryTests()
    {
        using var db = Open();
        db.Migrate();
        db.UpsertTeamSeasons([new TeamSeason(Bos, "2026-27", "Boston", "Celtics", "BOS"), new TeamSeason(Lal, "2026-27", "Los Angeles", "Lakers", "LAL")]);
        db.UpsertPlayers([new Player(1, "Jaylen Brown", 2016, 2026), new Player(2, "Luka Dončić", 2018, 2026), new Player(3, "Payton Pritchard", 2020, 2026)]);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _file, _file + "-wal", _file + "-shm" }) File.Delete(f);
    }

    private PivotDb Open() => new($"Data Source={_file};Pooling=False");

    private static Injury Hurt(string name, int team, string status = "Out", string part = "Foot", string detail = "Fracture", string side = "Left", DateOnly? back = null, int id = 0) =>
        new(id, name, team, status, part, detail, side, back, null);

    private InjuryService Service() => new(_ =>
    {
        Interlocked.Increment(ref _asked);
        return _fails is null ? Task.FromResult(_listed) : throw _fails;
    }, Open, () => _enabled, () => Today, null, _clock);

    private InjuryList Read(InjuryService s)
    {
        using var db = Open();
        return s.Read(db);
    }

    [Fact]
    public void An_injury_reads_in_a_line()
    {
        Assert.Equal("Out · foot · about 11 Jan", Hurt("A", Bos, back: new(2027, 1, 11)).Text(Today, Gb));
        Assert.Equal("Out · foot", Hurt("A", Bos, back: new(2026, 12, 20)).Text(Today, Gb)); // that day has passed
        Assert.Equal("Day-to-day · lower leg", Hurt("A", Bos, "Day-To-Day", "Lower Leg").Text(Today, Gb));
        Assert.Equal("Out · ACL", Hurt("A", Bos, part: "ACL").Text(Today, Gb));
        Assert.Equal("Out for the season · Achilles", Hurt("A", Bos, Injury.ForTheSeason, "Achilles", back: new(2027, 10, 1)).Text(Today, Gb));
        Assert.Equal("Left foot fracture. Expected back about 11 January. From ESPN.", Hurt("A", Bos, back: new(2027, 1, 11)).Tip(Today, Gb));
        Assert.True(Hurt("A", Bos).IsOut);
        Assert.False(Hurt("A", Bos, "Day-To-Day").IsOut);
    }

    [Fact]
    public void ESPNs_list_is_read()
    {
        using var doc = JsonDocument.Parse("""
            {"injuries":[{"id":"2","injuries":[
              {"status":"Out","date":"2026-12-27T20:00Z","athlete":{"displayName":"Jaylen Brown"},"details":{"type":"Foot","detail":"Not Specified","side":"Left","returnDate":"2027-01-11"}},
              {"status":"Out","athlete":{"displayName":"Gone Player"},"details":{"type":"Knee","fantasyStatus":{"description":"OFS"}}},
              {"status":"Day-To-Day","athlete":{"displayName":"No Details"}},
              {"athlete":{"displayName":"No Status"}}]},
             {"id":"999","injuries":[{"status":"Out","athlete":{"displayName":"All Star"}}]}]}
            """);
        var list = EspnInjuries.Parse(doc.RootElement)!;
        Assert.Equal(["Jaylen Brown", "Gone Player", "No Details"], list.Select(i => i.Name));
        Assert.Equal(("Out", "Foot", "", "Left", new DateOnly(2027, 1, 11), Bos), (list[0].Status, list[0].Part, list[0].Detail, list[0].Side, list[0].Returns!.Value, list[0].TeamId));
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 20, 0, 0, TimeSpan.Zero), list[0].Reported);
        Assert.Equal((Injury.ForTheSeason, ""), (list[1].Status, list[2].Part));
        using var other = JsonDocument.Parse("""{"error":"no"}""");
        Assert.Null(EspnInjuries.Parse(other.RootElement));
    }

    [Fact]
    public void Names_find_their_player()
    {
        IReadOnlyList<(int, string, int)> players = [(2, "Luka Dončić", Lal), (7, "Jalen Williams", Bos), (8, "Jalen Williams", Lal)];
        Assert.Equal([2, 8, 0, 0], InjuryService.Match([Hurt("Luka Doncic", Lal), Hurt("Jalen Williams", Lal), Hurt("New Rookie", Bos), Hurt("Jalen Williams", 5)], players).Select(i => i.PlayerId));
    }

    [Fact]
    public async Task The_list_is_kept_for_an_hour_and_tells_when_it_changes()
    {
        var service = Service();
        var changed = 0;
        service.Changed += (_, _) => changed++;
        await service.RefreshAsync();
        await service.RefreshAsync();
        Assert.Equal((1, 1), (_asked, changed));
        Assert.Equal("Jaylen Brown", Assert.Single(Read(service).All).Name);

        _clock.Now += TimeSpan.FromMinutes(61);
        await service.RefreshAsync();
        Assert.Equal((2, 1), (_asked, changed)); // the same list again
        _listed = [];
        _clock.Now += TimeSpan.FromMinutes(61);
        await service.RefreshAsync();
        Assert.Equal((3, 2), (_asked, changed));
        Assert.Empty(Read(service).All);
    }

    [Fact]
    public async Task Offline_the_old_list_stands_until_it_says_little()
    {
        var service = Service();
        await service.RefreshAsync();
        _fails = new HttpRequestException("offline");
        _clock.Now += TimeSpan.FromHours(30);
        await service.RefreshAsync();
        Assert.Single(Read(service).All);
        _clock.Now += TimeSpan.FromHours(20);
        Assert.Empty(Read(service).All);
    }

    [Fact]
    public async Task Nothing_is_asked_or_shown_when_the_user_says_so()
    {
        await Service().RefreshAsync();
        _enabled = false;
        var service = Service();
        await service.RefreshAsync();
        Assert.Equal(1, _asked);
        Assert.Empty(Read(service).All);
    }

    // ---- TV ----

    private const string Board = """
        {"events":[{"competitions":[{"competitors":[{"id":"2","homeAway":"home"},{"id":"13","homeAway":"away"}],
          "broadcasts":[{"market":"home","names":["NBC Sports BOS"]},{"market":"away","names":["NBA League Pass","Spectrum"]},{"market":"national","names":["ESPN","ABC"]}]}]}]}
        """;

    [Fact]
    public async Task Channels_come_with_the_national_ones_first_and_are_kept_a_while()
    {
        var asked = 0;
        var tv = new TvListings((_, _) => { asked++; return Task.FromResult(JsonDocument.Parse(Board)); }, () => _enabled, _clock);
        var channels = await tv.ForAsync(Today, Lal, Bos);
        Assert.Equal("NBA League Pass · ESPN · ABC · NBC Sports BOS (BOS) · Spectrum (LAL)", TvListings.Text(channels, id => id == Bos ? "BOS" : "LAL"));
        Assert.Equal(channels, await tv.ForAsync(Today, Bos, Lal)); // a neutral court
        Assert.Equal(1, asked);
        _clock.Now += TimeSpan.FromMinutes(31);
        await tv.ForAsync(Today, Lal, Bos);
        Assert.Equal(2, asked);
        _enabled = false;
        Assert.Empty(await tv.ForAsync(Today, Lal, Bos));
    }

    [Fact]
    public async Task Without_an_answer_there_are_no_channels()
    {
        var tv = new TvListings((_, _) => throw new HttpRequestException("offline"), () => true, _clock);
        Assert.Empty(await tv.ForAsync(Today, Lal, Bos));
    }

    // ---- The preview ----

    private static PlayerGameLine Line(string g, int player, int team, int pts) => new(g, player, team, 30, pts, 5, 1, 4, 4, 1, 1, 1, 1, pts / 2, pts, 0, 1, 0, 0, 5);
    private static TeamGameLine Team(string g, int team, bool home, int pts, int opp) => new(g, team, home, pts > opp, pts, 40, 10, 30, 25, 8, 5, 12, 20, 40, 85, 12, 30, 18, 22, pts - opp);

    private GameSummary Season(int games)
    {
        using var db = Open();
        for (var i = 0; i < games; i++)
        {
            var id = $"G{i}";
            var (home, away) = i % 2 == 0 ? (110, 100) : (90, 95);
            db.UpsertGames([new Game(id, "2026-27", "Regular Season", new DateOnly(2026, 12, 1).AddDays(i * 2), Bos, Lal, home, away)]);
            db.UpsertTeamGameLines([Team(id, Bos, true, home, away), Team(id, Lal, false, away, home)]);
            db.UpsertPlayerGameLines([Line(id, 1, Bos, 30), Line(id, 3, Bos, 10), Line(id, 2, Lal, 35)]);
        }
        db.UpsertSchedule([new ScheduledGame("NEXT", "2026-27", "Regular Season", Today, Bos, Lal, _clock.Now.AddHours(8), GameStatus.Scheduled)]);
        return db.GetGame("NEXT")!;
    }

    [Fact]
    public async Task A_preview_has_form_stats_meetings_who_is_out_and_who_to_watch()
    {
        var game = Season(7);
        var service = Service();
        await service.RefreshAsync();
        using var db = Open();
        var p = MatchupPreviews.Build(db, game, service, Gb);
        Assert.Equal((Lal, Bos), (p.Away.TeamId, p.Home.TeamId));
        Assert.Equal([true, false, true, false, true, false, true], p.Home.LastTen);
        Assert.Contains("Won their last game", p.Home.Facts);
        Assert.Contains("4–3 at home", p.Home.Facts);
        Assert.Equal("Out · foot", Assert.Single(p.Home.Injuries).Text);
        Assert.Empty(p.Away.Injuries);
        Assert.True(p.InjuriesKnown);
        Assert.Equal("Payton Pritchard", Assert.Single(p.Home.Watch).Name); // Brown is out
        Assert.Equal(7, p.Meetings.Count);
        Assert.Equal(("LAL 100–110 BOS", "13 Dec"), (p.Meetings[0].Text, p.Meetings[0].Day));
        Assert.Equal("BOS leads the season series 4–3", p.MeetingsText);
        Assert.Equal("", p.StatsNote);
        Assert.NotEmpty(p.Stats);
    }

    [Fact]
    public void A_first_game_says_so()
    {
        using var db = Open();
        var p = MatchupPreviews.Build(db, Season(0), null, Gb);
        Assert.Equal("Their first meeting this season", p.MeetingsText);
        Assert.Empty(p.Home.Facts);
        Assert.Empty(p.Home.Watch);
        Assert.False(p.InjuriesKnown);
    }

    [Theory]
    [InlineData(1, "Second night in a row")]
    [InlineData(2, "1 day's rest")]
    [InlineData(4, "3 days' rest")]
    [InlineData(20, null)]
    public void Rest_is_counted_from_the_last_game(int daysAgo, string? text)
    {
        var game = Season(0);
        Assert.Equal(text, MatchupPreviews.Rest([game with { GameId = "X", Date = Today.AddDays(-daysAgo) }, game], game));
    }
}
