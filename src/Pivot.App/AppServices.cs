using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Pivot.Core;
using Pivot.Core.Data;
using Pivot.Core.Games;
using Pivot.Core.Images;
using Pivot.Core.Live;
using Pivot.Core.Nba;
using Pivot.Core.Players;
using Pivot.Core.Stats;
using Pivot.Core.StatSearch;
using Pivot.Core.Sync;
using Pivot.Core.ViewModels;

namespace Pivot.App;

/// <summary>Composition root. Each consumer opens its own PivotDb (not thread-safe, never shared).</summary>
internal static class AppServices
{
    /// <summary>Where the database, pictures and error log live, as the app itself sees it.</summary>
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pivot");

    public static ServiceProvider Build(DispatcherQueue ui)
    {
        var services = new ServiceCollection();

        services.AddSingleton(new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30),
        });
        services.AddSingleton<INbaStatsClient>(sp =>
            new NbaStatsClient(sp.GetRequiredService<HttpClient>(), TimeSpan.FromMilliseconds(700)));

        var dir = DataFolder;
        Directory.CreateDirectory(dir);
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dir, "pivot.db"),
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString();
        services.AddSingleton<Func<PivotDb>>(() => new PivotDb(cs));

        // One instance only: pacing and de-duplication of downloads work within an instance.
        services.AddSingleton(new ImageCache(new SocketsHttpHandler(), Path.Combine(dir, "images")));

        // One instance: the league averages are computed once and dropped after each sync (see App's SyncCompleted handler).
        services.AddSingleton<LeagueAveragesCache>();

        services.AddSingleton(sp => new SyncService(
            sp.GetRequiredService<INbaStatsClient>(),
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            log: message => App.Log(null, message),
            espnPositions: async ct => sp.GetRequiredService<AppSettings>().LiveScores ? await EspnPositions.GetAsync(sp.GetRequiredService<HttpClient>(), ct)
                : new Dictionary<string, string>())); // whoever turned the live scores off doesn't want ESPN asked

        services.AddSingleton(sp =>
        {
            var sync = sp.GetRequiredService<SyncService>();
            return new ShellViewModel(
                (p, ct) => Task.Run(() => sync.RunAsync(p, ct), ct),
                a => ui.TryEnqueue(() => a()),
                sp.GetRequiredService<Func<PivotDb>>(),
                TimeProvider.System);
        });

        // One instance: every page shows the same scores, from one request.
        services.AddSingleton(sp => new LiveScores(
            (day, ct) => EspnScoreboard.GetAsync(sp.GetRequiredService<HttpClient>(), day, ct),
            sp.GetRequiredService<Func<PivotDb>>(),
            () => sp.GetRequiredService<ShellViewModel>().StartSyncAsync(),
            a => ui.TryEnqueue(() => a()),
            enabled: () => sp.GetRequiredService<AppSettings>().LiveScores,
            fetchResults: () => sp.GetRequiredService<AppSettings>().FetchResults));
        services.AddSingleton(sp => new SharedSummaries((id, ct) => EspnSummary.GetAsync(sp.GetRequiredService<HttpClient>(), id, ct)));
        services.AddTransient(sp => new LiveBoxFeed(sp.GetRequiredService<SharedSummaries>().GetAsync));
        services.AddSingleton(sp => new MiniPlayers(
            sp.GetRequiredService<GameViewModel>,
            sp.GetRequiredService<Pivot.Core.Shots.ShotChartService>(),
            sp.GetRequiredService<ShellViewModel>(),
            sp.GetRequiredService<LiveScores>(),
            sp.GetRequiredService<AppSettings>(),
            () =>
            {
                using var db = sp.GetRequiredService<Func<PivotDb>>()();
                return ScorePopups.Choices(db, sp.GetRequiredService<LiveScores>().Games, DateTimeOffset.UtcNow, TimeZoneInfo.Local, System.Globalization.CultureInfo.CurrentCulture);
            },
            () =>
            {
                using var db = sp.GetRequiredService<Func<PivotDb>>()();
                return PopupHints.Games(db, sp.GetRequiredService<LiveScores>().Games, DateTimeOffset.UtcNow, TimeZoneInfo.Local, System.Globalization.CultureInfo.CurrentCulture);
            }));

        services.AddTransient(sp => new StandingsViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            sp.GetRequiredService<AppSettings>().StandingsView));

        services.AddSingleton<Navigator>();

        services.AddSingleton(sp => new PlayerBioService(
            sp.GetRequiredService<INbaStatsClient>(),
            sp.GetRequiredService<Func<PivotDb>>()));

        // One instance: it runs in the background, and pages share its requests.
        services.AddSingleton(sp => new Pivot.Core.Awards.AwardsService(
            sp.GetRequiredService<INbaStatsClient>(),
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now)));

        // One instance: seasons keep coming in after the page that asked for them is left.
        services.AddSingleton(sp => new Pivot.Core.Quarters.QuarterStatsService(
            sp.GetRequiredService<INbaStatsClient>(),
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now)));

        // One instance: the pages share its requests.
        services.AddSingleton(sp => new Pivot.Core.SeasonFeeds.SeasonFeedService(
            sp.GetRequiredService<INbaStatsClient>(),
            sp.GetRequiredService<Func<PivotDb>>()));

        services.AddSingleton(sp => new Pivot.Core.Shots.ShotChartService(
            sp.GetRequiredService<INbaStatsClient>(),
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now)));

        // One instance: the pages share its list and its request.
        services.AddSingleton(sp => new Pivot.Core.Injuries.InjuryService(
            ct => EspnInjuries.GetAsync(sp.GetRequiredService<HttpClient>(), ct),
            sp.GetRequiredService<Func<PivotDb>>(),
            () => sp.GetRequiredService<AppSettings>().LiveScores, // whoever turned the live scores off doesn't want ESPN asked
            () => DateOnly.FromDateTime(DateTime.Now),
            a => ui.TryEnqueue(() => a())));

        services.AddSingleton(sp => new TvListings(
            (day, ct) => TvListings.GetAsync(sp.GetRequiredService<HttpClient>(), day, ct),
            () => sp.GetRequiredService<AppSettings>().LiveScores));

        // Singleton so the comparison survives navigation.
        services.AddSingleton(sp => new CompareViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            sp.GetRequiredService<PlayerBioService>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            a => ui.TryEnqueue(() => a()),
            sp.GetRequiredService<LeagueAveragesCache>(),
            sp.GetRequiredService<Pivot.Core.SeasonFeeds.SeasonFeedService>()));

        services.AddTransient(sp => new SavedViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            sp.GetRequiredService<GameDetailsService>(),
            a => ui.TryEnqueue(() => a())));

        // One instance: every bookmark button follows it.
        services.AddSingleton(sp => new SavedMarks(sp.GetRequiredService<Func<PivotDb>>()));

        // First asked for after the database is migrated: its constructor reads the settings table.
        services.AddSingleton(sp => new AppSettings(sp.GetRequiredService<Func<PivotDb>>()));

        services.AddSingleton<LocalLanguageModel>();
        services.AddSingleton<ILocalModel>(sp =>
        {
            var settings = sp.GetRequiredService<AppSettings>();
            return new SwitchedModel(sp.GetRequiredService<LocalLanguageModel>(), () => settings.OnDeviceAi);
        });

        services.AddTransient(sp => new SettingsViewModel(
            sp.GetRequiredService<AppSettings>(),
            sp.GetRequiredService<ShellViewModel>(),
            sp.GetRequiredService<Func<PivotDb>>(),
            sp.GetRequiredService<ImageCache>(),
            sp.GetRequiredService<LocalLanguageModel>(), // the model itself, not the user's switch
            () => DateOnly.FromDateTime(DateTime.Now),
            Path.Combine(dir, "pivot.db"),
            a => ui.TryEnqueue(() => a())));

        services.AddTransient(sp => new PlayersViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            a => ui.TryEnqueue(() => a()),
            sp.GetRequiredService<AppSettings>(),
            sp.GetRequiredService<Pivot.Core.SeasonFeeds.SeasonFeedService>()));

        services.AddSingleton<StatRecordsCache>();
        services.AddTransient(sp => new RecordsViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            a => ui.TryEnqueue(() => a()),
            sp.GetRequiredService<StatRecordsCache>(),
            sp.GetRequiredService<AppSettings>()));

        services.AddTransient(sp => new StatSearchViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            a => ui.TryEnqueue(() => a()),
            sp.GetRequiredService<ILocalModel>(),
            sp.GetRequiredService<AppSettings>(),
            sp.GetRequiredService<Pivot.Core.Awards.AwardsService>(),
            sp.GetRequiredService<Pivot.Core.Quarters.QuarterStatsService>(),
            sp.GetRequiredService<Pivot.Core.SeasonFeeds.SeasonFeedService>()));

        services.AddTransient(sp => new PlayerViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            sp.GetRequiredService<PlayerBioService>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            a => ui.TryEnqueue(() => a()),
            sp.GetRequiredService<LeagueAveragesCache>(),
            sp.GetRequiredService<Pivot.Core.Awards.AwardsService>(),
            sp.GetRequiredService<LiveScores>(),
            injuries: sp.GetRequiredService<Pivot.Core.Injuries.InjuryService>(),
            feeds: sp.GetRequiredService<Pivot.Core.SeasonFeeds.SeasonFeedService>(),
            similar: sp.GetRequiredService<Pivot.Core.Players.SimilarSeasons>()));

        services.AddSingleton(sp => new Pivot.Core.Players.SimilarSeasons(sp.GetRequiredService<Func<PivotDb>>()));

        services.AddSingleton(sp => new GameDetailsService(
            sp.GetRequiredService<INbaStatsClient>(),
            sp.GetRequiredService<Func<PivotDb>>()));

        // One instance each: the pages share their requests.
        services.AddSingleton(sp => new RotationService(sp.GetRequiredService<INbaStatsClient>(), sp.GetRequiredService<Func<PivotDb>>()));
        services.AddSingleton(sp => new WinChanceService(
            (day, ct) => EspnScoreboard.GetAsync(sp.GetRequiredService<HttpClient>(), day, ct),
            (id, ct) => EspnSummary.GetAsync(sp.GetRequiredService<HttpClient>(), id, ct),
            sp.GetRequiredService<Func<PivotDb>>(),
            () => sp.GetRequiredService<AppSettings>().LiveScores)); // whoever turned the live scores off doesn't want ESPN asked

        services.AddTransient(sp => new GameViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            sp.GetRequiredService<GameDetailsService>(),
            a => ui.TryEnqueue(() => a()),
            live: sp.GetRequiredService<LiveScores>(), feed: sp.GetRequiredService<LiveBoxFeed>(),
            injuries: sp.GetRequiredService<Pivot.Core.Injuries.InjuryService>(), tv: sp.GetRequiredService<TvListings>(),
            chances: sp.GetRequiredService<WinChanceService>(), rotations: sp.GetRequiredService<RotationService>()));

        services.AddTransient(sp => new TeamViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            a => ui.TryEnqueue(() => a()),
            details: sp.GetRequiredService<GameDetailsService>(),
            injuries: sp.GetRequiredService<Pivot.Core.Injuries.InjuryService>()));

        services.AddTransient(sp => new PlayoffsViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            a => ui.TryEnqueue(() => a())));

        services.AddTransient(sp => new TeamsViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            a => ui.TryEnqueue(() => a())));

        services.AddTransient(sp => new TeamCompareViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            a => ui.TryEnqueue(() => a())));

        services.AddSingleton<MilestoneCache>();
        services.AddTransient(sp => new HomeViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            a => ui.TryEnqueue(() => a()),
            sp.GetRequiredService<GameDetailsService>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            live: sp.GetRequiredService<LiveScores>(),
            milestones: sp.GetRequiredService<MilestoneCache>(),
            injuries: sp.GetRequiredService<Pivot.Core.Injuries.InjuryService>(),
            chances: sp.GetRequiredService<WinChanceService>()));

        services.AddTransient(sp => new GamesViewModel(
            sp.GetRequiredService<Func<PivotDb>>(),
            () => DateOnly.FromDateTime(DateTime.Now),
            details: sp.GetRequiredService<GameDetailsService>(),
            dispatch: a => ui.TryEnqueue(() => a()),
            live: sp.GetRequiredService<LiveScores>(),
            chances: sp.GetRequiredService<WinChanceService>()));

        return services.BuildServiceProvider();
    }
}
