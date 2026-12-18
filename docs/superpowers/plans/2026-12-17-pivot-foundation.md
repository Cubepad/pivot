# Pivot — Plan 1: Foundation, Data Sync and Standings

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A running WinUI 3 app with the Pivot navigation shell, a local database that syncs every NBA season since 1996–97 from NBA.com in the background, and a working Standings page as the first screen built on that data.

**Architecture:** The solution has three projects. `Pivot.Core` is a plain .NET library holding the NBA.com client, the SQLite database, the sync service and the view models, all testable without Windows UI. `Pivot.App` is the WinUI 3 app containing views, navigation and startup. `Pivot.Core.Tests` holds the xUnit tests. The app reads only from the local database, and the sync service fills that database in the background.

**Tech Stack:** C# / .NET 10, WinUI 3 (Windows App SDK 2.x), CommunityToolkit.Mvvm, Microsoft.Data.Sqlite, Microsoft.Extensions.DependencyInjection, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-17-pivot-design.md`

**Later plans (not in this one):** Plan 2 covers players and Compare (three modes, up to 4 players, saved comparisons). Plan 3 covers game pages (box score, play-by-play on demand, game-flow graph). Plan 4 covers team pages (overview, splits, schedule sparklines, team vs team). Plan 5 covers Home, global search and visual polish.

## Before you start: what to install

1. **Windows 10 or 11.**
2. **Visual Studio 2026 Community** (free) with the **WinUI application development** workload. The quickest setup is in PowerShell: `winget configure -f https://aka.ms/winui-config`, which installs Visual Studio with the right workloads and turns on Developer Mode. Or install it manually, tick that workload, then turn on Settings → System → For developers → **Developer Mode**.
3. **Git** (`winget install Git.Git`), plus a GitHub repository if you want backups.
4. *(Optional)* **DB Browser for SQLite**, to look inside the local database while developing.

*Check:* Visual Studio → Create a new project → search "WinUI" → the **WinUI Blank App (Packaged)** C# template appears. If it doesn't, open the Visual Studio Installer, choose Modify, and tick the workload again.

## Global Constraints

- Seasons covered: every season from **1996–97** to the current one, both **Regular Season** and **Playoffs**.
- Data source: NBA.com stats endpoints at `https://stats.nba.com/stats/{endpoint}`, using `nba_api`'s docs as the endpoint map. No Python.
- Free only: no paid APIs and no server.
- Requests are paced: **at least 700 ms between requests**, one at a time.
- Retries: up to **3 retries** with backoff of **2 s, 4 s, 8 s** on HTTP 429, 5xx or timeouts. Request timeout is **30 s**.
- UI never waits on the network for synced data. Views read from SQLite only.
- Database file: `%LOCALAPPDATA%\Pivot\pivot.db`.
- Target framework: Core and tests use `net10.0`. The app uses `net10.0-windows10.0.19041.0`.

## Review Focus

1. **NBA.com blocks or changes a response** (403, HTML instead of JSON, renamed column). Sync must record the failure for that season, keep going with other seasons, keep existing data, and show an error, not crash. *(Tests in Tasks 2 and 6.)*
2. **App closed mid-sync.** A season is only marked complete after all its data is committed in one transaction, so next launch redoes it rather than leaving it half-synced. *(Task 6.)*
3. **Offline launch.** The app opens and shows whatever is in the database, and sync failure never throws into the UI. *(Task 6.)*
4. **Franchises renamed or moved** (Seattle SuperSonics → Oklahoma City Thunder, New Jersey → Brooklyn Nets, Charlotte Bobcats → Hornets). Teams are keyed by `TEAM_ID`, with the name and abbreviation stored per season. *(Task 3.)*
5. **Empty results**, such as the current season's playoffs before they start, or no games yet. An empty result set is valid and stores nothing. *(Task 4.)*

---

### Task 1: Solution skeleton and navigation shell

**Files:**
- Create: `Pivot.sln`, `src/Pivot.Core/Pivot.Core.csproj`, `src/Pivot.App/` (from the WinUI Blank App (Packaged) template, project name `Pivot.App`), `tests/Pivot.Core.Tests/Pivot.Core.Tests.csproj`, `.gitignore` (Visual Studio template)
- Modify: `src/Pivot.App/MainWindow.xaml`, `src/Pivot.App/MainWindow.xaml.cs`
- Create: `src/Pivot.App/Views/PlaceholderPage.xaml(.cs)`, `src/Pivot.Core/Seasons.cs`
- Test: `tests/Pivot.Core.Tests/SeasonsTests.cs`

**Interfaces:**
- Produces: `static class Seasons { string Current(DateOnly today); IReadOnlyList<string> All(DateOnly today); }`. Season IDs use the format `"2026-27"`. `All` runs newest first, down to `"1996-97"`.

- [ ] **Step 1:** `git init`. Create the solution and three projects, with references App → Core and Tests → Core. Add NuGet packages: Core gets `CommunityToolkit.Mvvm` and `Microsoft.Data.Sqlite`. App gets `Microsoft.Extensions.DependencyInjection`. Tests get `xunit`, `xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk`.
- [ ] **Step 2: Write the failing tests**

```csharp
[Theory]
[InlineData(2026, 12, 17, "2026-27")]
[InlineData(2026, 7, 1, "2025-26")]   // offseason belongs to the season just finished
[InlineData(2026, 10, 1, "2026-27")]  // new season starts in October
public void Current_season_from_date(int y, int m, int d, string expected) =>
    Assert.Equal(expected, Seasons.Current(new DateOnly(y, m, d)));

[Fact]
public void All_runs_newest_first_down_to_1996_97()
{
    var all = Seasons.All(new DateOnly(2026, 12, 17));
    Assert.Equal("2026-27", all[0]);
    Assert.Equal("1996-97", all[^1]);
    Assert.Equal(31, all.Count);
}
```

- [ ] **Step 3:** Run `dotnet test`. Expected: FAIL, because `Seasons` isn't defined yet.
- [ ] **Step 4:** Implement `Seasons`. A season starts in October: if the month is 10 or later, the season is `year-(year+1)`, otherwise `(year-1)-year`. The second part is two digits.
- [ ] **Step 5:** Run `dotnet test`. Expected: PASS.
- [ ] **Step 6:** In `MainWindow.xaml`, add a `NavigationView` with items **Home, Compare, Teams, Standings, Games, Saved**, an `AutoSuggestBox` in the NavigationView's `AutoSuggestBox` slot (does nothing yet), and a `Frame` that navigates to `PlaceholderPage` showing the item's name. Use Mica as the window backdrop. Set the window title to **Pivot**.
- [ ] **Step 7:** Press F5. Expected: the Pivot window opens, and clicking each item shows its name.
- [ ] **Step 8:** Commit: `git commit -am "Solution skeleton, nav shell, season helper"`

### Task 2: NBA.com stats client

**Files:**
- Create: `src/Pivot.Core/Nba/NbaStatsClient.cs`, `src/Pivot.Core/Nba/StatsTable.cs`, `src/Pivot.Core/Nba/NbaApiException.cs`
- Test: `tests/Pivot.Core.Tests/NbaStatsClientTests.cs`, plus `tests/Pivot.Core.Tests/Fakes/FakeHandler.cs` (a scripted `HttpMessageHandler` returning queued responses and recording requests)

**Interfaces:**
- Produces:
  - `sealed class StatsTable { string Name; IReadOnlyList<string> Headers; IReadOnlyList<JsonElement[]> Rows; T Get<T>(JsonElement[] row, string column); }`. `Get` throws `NbaApiException` naming the missing column.
  - `interface INbaStatsClient { Task<IReadOnlyList<StatsTable>> GetAsync(string endpoint, IReadOnlyDictionary<string,string> parameters, CancellationToken ct); }`
  - `NbaStatsClient(HttpClient http, TimeSpan minInterval, Func<TimeSpan, CancellationToken, Task>? delay = null)`. `delay` is injectable so tests don't really sleep.
  - `class NbaApiException : Exception { int? StatusCode; }`

- [ ] **Step 1: Write the failing tests**
  - `Sends_browser_like_headers`: the recorded request has `User-Agent` (a desktop Chrome string), `Referer: https://www.nba.com/`, `Origin: https://www.nba.com` and `Accept: application/json`, and its URL is `https://stats.nba.com/stats/leaguegamelog?Season=2025-26&...` with parameters in order.
  - `Parses_resultSets_into_tables`: given `{"resultSets":[{"name":"LeagueGameLog","headers":["GAME_ID","PTS"],"rowSet":[["0022500001",112]]}]}`, `tables[0].Name == "LeagueGameLog"` and `Get<int>(row,"PTS") == 112`. The single `"resultSet"` object form must also parse.
  - `Retries_429_with_backoff_then_succeeds`: responses 429, 429, 200. The result parses, and the recorded delays include 2 s and 4 s.
  - `Throws_after_three_retries`: four 503 responses throw `NbaApiException` with `StatusCode == 503`.
  - `Html_response_throws_NbaApiException`: a 200 response with `text/html` body `<html>` throws `NbaApiException`, not a JSON exception. *(Review Focus 1.)*
  - `Missing_column_names_the_column`: `Get<int>(row,"REB")` on a table without REB throws with a message containing `"REB"`.
  - `Paces_requests`: two calls in a row record a wait of at least 700 ms before the second.
- [ ] **Step 2:** Run `dotnet test --filter NbaStatsClientTests`. Expected: FAIL.
- [ ] **Step 3:** Implement `NbaStatsClient`. Use `System.Text.Json`. Serialise calls with a `SemaphoreSlim(1)`, track the last request time, and wait out `minInterval`. Copy the default header set from `nba_api`'s current `library/http.py`.
- [ ] **Step 4:** Run the tests. Expected: PASS.
- [ ] **Step 5:** Commit: `"NBA.com stats client with pacing and retries"`

### Task 3: Local database

**Files:**
- Create: `src/Pivot.Core/Data/PivotDb.cs`, `src/Pivot.Core/Data/Schema.sql` (embedded resource), `src/Pivot.Core/Data/Records.cs`
- Test: `tests/Pivot.Core.Tests/PivotDbTests.cs` (uses `Data Source=:memory:` with a shared open connection)

**Interfaces:**
- Produces:
  - Records: `TeamSeason(int TeamId, string Season, string City, string Name, string Abbreviation)`, `Player(int PlayerId, string Name, int FromYear, int ToYear)`, `Game(string GameId, string Season, string SeasonType, DateOnly Date, int HomeTeamId, int AwayTeamId, int? HomePts, int? AwayPts)`, `PlayerGameLine(string GameId, int PlayerId, int TeamId, double Min, int Pts, int Reb, int Oreb, int Dreb, int Ast, int Stl, int Blk, int Tov, int Pf, int Fgm, int Fga, int Fg3m, int Fg3a, int Ftm, int Fta, int PlusMinus)`, `TeamGameLine(string GameId, int TeamId, bool IsHome, bool Won, ...same stat fields as PlayerGameLine minus PlayerId/Min)`, `StandingRow(string Season, int TeamId, string Conference, int ConfRank, int Wins, int Losses, double WinPct, double GamesBack, string Home, string Road, string Last10, string Streak)`, `SeasonSyncState(string Season, string SeasonType, DateTimeOffset? CompletedAt, string? LastError)`
  - `class PivotDb : IDisposable` with `PivotDb(string connectionString)`, `void Migrate()`, and `T InTransaction<T>(Func<PivotDb,T> work)`. Upserts: `UpsertTeamSeasons`, `UpsertPlayers`, `UpsertGames`, `UpsertPlayerGameLines`, `UpsertTeamGameLines`, `ReplaceStandings(string season, IEnumerable<StandingRow>)`, `SetSyncState(SeasonSyncState)`. Reads: `GetSyncState(string season, string seasonType) -> SeasonSyncState?`, `GetStandings(string season) -> IReadOnlyList<StandingRow>`, `GetTeamSeason(int teamId, string season) -> TeamSeason?`.
  - Tables: `team_seasons` (key: team_id, season), `players`, `games`, `player_game_lines` (key: game_id, player_id), `team_game_lines` (key: game_id, team_id), `standings` (key: season, team_id), `sync_state` (key: season, season_type), `pbp_cache` (game_id, json, fetched_at, created now for Plan 3), and `schema_version`.

- [ ] **Step 1: Write the failing tests**
  - `Migrate_is_idempotent`: calling it twice doesn't throw, and `schema_version` is 1.
  - `Upsert_twice_keeps_one_row`: upserting the same `PlayerGameLine` twice, the second with `Pts` changed, leaves one row with the new value.
  - `Franchise_name_stored_per_season`: team 1610612760 is "Seattle SuperSonics" in `"2007-08"` and "Oklahoma City Thunder" in `"2008-09"`, and `GetTeamSeason` returns each correctly. *(Review Focus 4.)*
  - `Transaction_rolls_back_on_exception`: lines upserted inside `InTransaction` that then throws leave zero rows. *(Review Focus 2.)*
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement. Turn on WAL mode (`PRAGMA journal_mode=WAL`), use `INSERT ... ON CONFLICT DO UPDATE` for upserts, and index `player_game_lines(player_id)`, `team_game_lines(team_id)` and `games(season, date)`.
- [ ] **Step 4:** Run. Expected: PASS.
- [ ] **Step 5:** Commit: `"SQLite schema and data access"`

### Task 4: Endpoint mappers (game logs, players, standings)

**Files:**
- Create: `src/Pivot.Core/Nba/Mappers.cs`
- Create fixtures: `tests/Pivot.Core.Tests/Fixtures/leaguegamelog_team.json`, `leaguegamelog_player.json`, `commonallplayers.json`, `leaguestandingsv3.json`. Save one real response from each endpoint for 2025-26, trimmed to about 4 rows, and an `empty_resultset.json`.
- Test: `tests/Pivot.Core.Tests/MapperTests.cs`

**Interfaces:**
- Consumes: `StatsTable` (Task 2), records (Task 3).
- Produces (all static on `Mappers`):
  - `(IReadOnlyList<Game> Games, IReadOnlyList<TeamGameLine> Lines, IReadOnlyList<TeamSeason> Teams) FromTeamGameLog(StatsTable t, string season, string seasonType)`
  - `IReadOnlyList<PlayerGameLine> FromPlayerGameLog(StatsTable t)`
  - `IReadOnlyList<Player> FromCommonAllPlayers(StatsTable t)`
  - `IReadOnlyList<StandingRow> FromStandings(StatsTable t, string season)`
- Endpoints the sync will call with these mappers (exact parameters):
  - `leaguegamelog`: `Counter=0, Direction=ASC, LeagueID=00, PlayerOrTeam=T|P, Season={season}, SeasonType={Regular Season|Playoffs}, Sorter=DATE`
  - `commonallplayers`: `IsOnlyCurrentSeason=0, LeagueID=00, Season={current}`
  - `leaguestandingsv3`: `LeagueID=00, Season={season}, SeasonType=Regular Season`

- [ ] **Step 1: Write the failing tests**
  - `Team_log_makes_one_game_per_GAME_ID`: two team rows for the same game (`"OKC vs. DAL"` and `"DAL @ OKC"`) give one `Game` with OKC as home team, both scores filled, and two `TeamGameLine`s with the right `IsHome` and `Won` (from `WL`).
  - `Player_log_maps_stats`: the fixture's first row maps `PTS`, `REB`, `AST`, `FG3M` and `PLUS_MINUS` to the same values as in the JSON.
  - `Standings_maps_record_and_rank`: the fixture's first row maps `TeamID`, `Conference`, `PlayoffRank` → `ConfRank`, `WINS`, `LOSSES`, `WinPCT`, `ConferenceGamesBack`, `HOME`, `ROAD`, `L10` and `strCurrentStreak`.
  - `Empty_result_returns_empty_lists`: `empty_resultset.json` gives empty lists for every mapper, with no exception. *(Review Focus 5.)*
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement. Home vs away comes from `MATCHUP`: `" vs. "` means home and `" @ "` means away. Team name and abbreviation come from `TEAM_NAME` and `TEAM_ABBREVIATION` per season. `MIN` can be a number or `"MM:SS"`, so handle both.
- [ ] **Step 4:** Run. Expected: PASS.
- [ ] **Step 5:** Commit: `"Mappers for game logs, players and standings"`

### Task 5: Sync service

**Files:**
- Create: `src/Pivot.Core/Sync/SyncService.cs`, `src/Pivot.Core/Sync/SyncProgress.cs`
- Test: `tests/Pivot.Core.Tests/SyncServiceTests.cs` (uses a fake `INbaStatsClient` that returns fixtures and can be told to fail for a given season)

**Interfaces:**
- Consumes: `INbaStatsClient`, `PivotDb`, `Mappers`, `Seasons`.
- Produces:
  - `record SyncProgress(string Season, string SeasonType, int Done, int Total, string? Error)`
  - `class SyncService { SyncService(INbaStatsClient client, Func<PivotDb> openDb, Func<DateOnly> today); Task RunAsync(IProgress<SyncProgress>? progress, CancellationToken ct); }`

**Behaviour:**
1. Fetch players (`commonallplayers`) once per run.
2. For each season in `Seasons.All(today)` (newest first), and each season type (Regular Season, then Playoffs):
   - Skip it if `sync_state.CompletedAt` is set **and** it isn't the current season. The current season is always refreshed, since it's only two log calls.
   - Fetch the team log, player log and (for Regular Season) standings, then write them all in **one** `InTransaction`, including `SetSyncState(CompletedAt = now, LastError = null)`.
   - If anything fails, store `LastError` (outside that transaction), report it in progress, and continue with the next season.
3. `RunAsync` never throws except on cancellation.

- [ ] **Step 1: Write the failing tests**
  - `Syncs_newest_season_first`: the first season requested is `"2026-27"`.
  - `Skips_completed_past_seasons`: on a second run, past seasons make no requests, but `"2026-27"` is requested again.
  - `Failure_in_one_season_does_not_stop_others`: if `"2010-11"` throws `NbaApiException(403)`, its `LastError` is set, `CompletedAt` is null, and `"2009-10"` still completes. *(Review Focus 1.)*
  - `Cancelled_mid_season_leaves_season_incomplete`: cancelling while a season's player log is being fetched leaves that season with `CompletedAt == null` and none of its game lines stored. *(Review Focus 2.)*
  - `Never_throws_when_offline`: a client that always throws `HttpRequestException` completes `RunAsync` normally, with errors reported. *(Review Focus 3.)*
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run. Expected: PASS.
- [ ] **Step 5:** Commit: `"Background season sync"`

### Task 6: App startup, dependency injection and sync status

**Files:**
- Modify: `src/Pivot.App/App.xaml.cs`, `src/Pivot.App/MainWindow.xaml(.cs)`
- Create: `src/Pivot.Core/ViewModels/ShellViewModel.cs`
- Test: `tests/Pivot.Core.Tests/ShellViewModelTests.cs`

**Interfaces:**
- Consumes: `SyncService`, `SyncProgress`.
- Produces: `partial class ShellViewModel : ObservableObject { [ObservableProperty] string SyncStatusText; [ObservableProperty] bool IsSyncing; [ObservableProperty] string? LastSyncError; Task StartSyncAsync(); void OnProgress(SyncProgress p); }`

- [ ] **Step 1: Write the failing tests**
  - `Progress_updates_status_text`: `OnProgress(new("2019-20","Regular Season",3,62,null))` makes `SyncStatusText == "Syncing 2019-20 · 3 of 62"`.
  - `Error_is_kept_but_sync_continues`: a progress update with `Error = "HTTP 403"` sets `LastSyncError` to contain `"2019-20"` and `"403"`, and `IsSyncing` stays true.
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement the view model. Then in `App.xaml.cs`, build a `ServiceCollection`: an `HttpClient` with a 30 s timeout, `NbaStatsClient` with 700 ms pacing, `PivotDb` factory pointing at `%LOCALAPPDATA%\Pivot\pivot.db` (create the folder and call `Migrate()` on startup), `SyncService`, and `ShellViewModel`. After the window opens, call `StartSyncAsync()` without awaiting it on the UI thread. In `MainWindow`, show `SyncStatusText` in the `NavigationView` footer, and an `InfoBar` (Severity Warning, closable) when `LastSyncError` is set. Marshal progress to the UI thread with `DispatcherQueue`.
- [ ] **Step 4:** Run the tests. Expected: PASS. Then press F5. Expected: the footer shows "Syncing 2026-27 · …" and counts up, and `pivot.db` grows. Turn off Wi-Fi and relaunch: the app opens normally and shows a warning bar, with no crash. *(Review Focus 3.)*
- [ ] **Step 5:** Commit: `"Startup wiring and live sync status"`

### Task 7: Standings page

**Files:**
- Create: `src/Pivot.Core/ViewModels/StandingsViewModel.cs`, `src/Pivot.App/Views/StandingsPage.xaml(.cs)`
- Modify: `src/Pivot.App/MainWindow.xaml.cs` (Standings item navigates to `StandingsPage`)
- Test: `tests/Pivot.Core.Tests/StandingsViewModelTests.cs`

**Interfaces:**
- Consumes: `PivotDb.GetStandings`, `PivotDb.GetTeamSeason`, `Seasons`.
- Produces: `partial class StandingsViewModel : ObservableObject { IReadOnlyList<string> SeasonOptions; [ObservableProperty] string SelectedSeason; [ObservableProperty] string View; /* "East" | "West" | "League" */ ObservableCollection<StandingRowVm> Rows; [ObservableProperty] string SortColumn; [ObservableProperty] bool SortDescending; void Load(); void SortBy(string column); }` and `record StandingRowVm(int Rank, string Team, string Abbreviation, int Wins, int Losses, double WinPct, double GamesBack, string Home, string Road, string Last10, string Streak)`

- [ ] **Step 1: Write the failing tests** (seed an in-memory `PivotDb` with 4 standings rows for `"2025-26"`, 2 East and 2 West)
  - `Defaults_to_current_season_and_East_by_rank`: `SelectedSeason == "2026-27"` when today is 2026-12-17, `View == "East"`, and rows are ordered by `ConfRank` ascending.
  - `League_view_sorts_by_win_pct`: with `SelectedSeason = "2025-26"` and `View = "League"`, all 4 teams are ordered by `WinPct` descending, and `Rank` is renumbered 1 to 4.
  - `SortBy_same_column_twice_flips_direction`: `SortBy("Wins")` twice changes `SortDescending` from true to false.
  - `Team_names_use_that_seasons_name`: a `"2007-08"` row for team 1610612760 shows "Seattle SuperSonics". *(Review Focus 4.)*
  - `Season_with_no_data_shows_empty_list`: selecting `"1996-97"` before it has synced gives empty `Rows`, with no exception.
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement the view model. Then build `StandingsPage`: a season `ComboBox`, a `SelectorBar` (East | West | League), and a `ListView` with a header row of clickable column buttons calling `SortBy`. Columns: Rank, Team, W, L, PCT (3 decimals), GB, Home, Road, L10, Streak. Shade the playoff spots (ranks 1–6) and play-in spots (7–10) subtly in conference views. When `Rows` is empty, show "This season hasn't synced yet."
- [ ] **Step 4:** Run the tests. Expected: PASS. Press F5 and open Standings. Expected: real current standings appear, and switching to 2007-08 shows the Seattle SuperSonics.
- [ ] **Step 5:** Commit: `"Standings page"`

---

## Note on a change from the design

The design says full box scores are synced for every season. The league game logs synced here already contain every player's full stat line for every game, so box score **stats** are covered. What they don't contain is **starter vs bench** and players' positions in that game. Fetching those for every past game would take about 37,000 extra requests. Plan 3 fetches them on demand, together with play-by-play, the first time a game page is opened, and keeps them.
