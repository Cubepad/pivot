# Pivot Plan 6: Home, Search, Logos, Headshots and Team Washes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the app a face:
- team logos (first), then player headshots, cached on disk so they work offline;
- team colour washes on team and game pages;
- a real Home page;
- one search box for players, teams and games;
- a bounded round of polish and fixes carried over from Plan 5.

**Architecture:**
- **Core** owns everything testable:
  - the image cache: URLs, pacing, retries, the disk layout, and spotting missing headshots;
  - the wash colour maths and its contrast checks;
  - search parsing and ranking;
  - the Home view model.
- **App:**
  - `TeamLogo` shows a cached logo, or a coloured abbreviation badge until it loads or when there is none.
  - `PersonPicture.ProfilePicture` receives cached headshots.
  - `TeamWash` paints a gradient behind team and game pages.
- **Data:** no schema change for images, which live as files. Search reads existing tables.

**Tech Stack:** C#/.NET 10, WinUI 3 (Windows App SDK 2.7.2, packaged), CommunityToolkit.Mvvm 8.4.2, Microsoft.Data.Sqlite, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-17-pivot-design.md`:
- §6 (Home, Navigation);
- roadmap row 6;
- "Team logos and player headshots (added 2026-12-18)";
- the "Team colour washes" bullet under "More for Plan 5".

Carry-overs come from Plan 5's final review and the schedule fix (see Notes on choices).

## Global Constraints

- **Build and tests:**
  - Tests: `dotnet test tests/Pivot.Core.Tests` (493 pass at the start).
  - The app builds with `dotnet build src/Pivot.App -p:Platform=x64` and must end with **0 warnings, 0 errors** after every task.
  - dotnet is `"C:\Program Files\dotnet\dotnet.exe"`, with `DOTNET_CLI_TELEMETRY_OPTOUT=1`.
- **Threading:**
  - Season-sized reads and every network or disk image read run off the UI thread.
  - A `PivotDb` is never shared across threads; each operation opens its own through `Func<PivotDb>`.
  - VM state changes only through `dispatch`, and newer loads win.
- **Image URLs** (verified 2026-12-20):
  - Logo: `https://cdn.nba.com/logos/nba/{teamId}/primary/L/logo.svg` (SVG).
  - Headshot: `https://cdn.nba.com/headshots/nba/latest/260x190/{playerId}.png` (PNG).
- **Missing headshots:** the CDN answers an unknown player with HTTP 200 and a generic silhouette, the same bytes for every unknown id.
  - The cache fetches the silhouette once, from player id `0`, and stores its SHA-256.
  - Any headshot with those exact bytes counts as missing.
  - A 404 also counts as missing.
- **Image cache on disk:**
  - Location: `%LOCALAPPDATA%\Pivot\images\teams\{teamId}.svg` and `…\players\{playerId}.png`.
  - Writes go to a temp file first, then the file is moved into place.
  - A missing image writes `{id}.missing`, containing the UTC time in `"O"` format. It is retried after **30 days**.
  - A failed download writes nothing, so the next view retries.
- **Image pacing:**
  - Downloads use their own `HttpClient`. They run one at a time, at least **250 ms** apart.
  - They are retried on 429, 5xx and timeouts, with backoff of 2 s, 4 s and 8 s, then given up for this session.
  - Concurrent requests for the same image share one download.
  - The User-Agent is the same as the stats client's.
- **Logos:**
  - Each logo is keyed by the team id as stored.
  - The one exception is team `1610612760` before season `2008-09` (Seattle). It shows the `SEA` badge, never the Thunder logo.
- **Placeholders:**
  - Team: a rounded badge with the abbreviation in the team's `Visible` colour, the same size as the logo.
  - Player: `PersonPicture` initials, as today.
  - Images fade in over **150 ms**. There is no fade when the image is already cached.
- **Team washes:**
  - Each wash is a gradient of the team's primary colour, from `TeamColors.Visible`. On a game page the pair comes from `TeamColors.ForGame`.
  - Opacity at the strongest stop:
    - **0.16** in dark theme and **0.10** in light theme;
    - lowered if needed, so that body text keeps contrast **≥ 4.5:1** against the blended background, using white text and `#202020` in dark, and black text and `#F3F3F3` in light.
  - Team page: the colour runs from the top-left and fades to transparent at **60%** of the width.
  - Game page: the away colour runs from the left edge and the home colour from the right edge. Both fade to transparent by **45%** from their edge.
  - When transparency effects are off (`UISettings.AdvancedEffectsEnabled == false`) or Mica isn't supported, a flat tint of the same colour at **half** that opacity replaces the gradient.
- **Search:**
  - The shell box placeholder is `"Search players, teams and games"`.
  - At most **3** teams, **5** games and **6** players, shown in that order with a section header for each group.
  - Results appear after **2** or more characters.

## Review Focus

1. **Many images requested at once.** For example, Standings with 30 logos, or scrolling a long Compare search list. Expect:
   - downloads stay one at a time and paced;
   - each image is downloaded once;
   - recycled list rows never show another team's or player's picture.
   *Task 1 tests de-duplication and pacing. Task 2 checks recycling by reading.*
2. **Offline and failures.** Expect:
   - placeholders, never broken-image icons;
   - no crash;
   - no repeated hammering: one failed attempt per image per session.
   - A corrupt cached file falls back to the placeholder and is deleted.
   *Task 1 tests these.*
3. **Washes and contrast for every team in both themes,** including near-black teams (Brooklyn, San Antonio) and very light ones. Text must always pass 4.5:1. *Task 5 tests all 30 teams plus Seattle in both themes.*
4. **Search input that matches nothing, or is ambiguous.** "LA" matches two teams. "Hornets" names a current and a historical team. A date with no games. Single-letter input. Expect sensible groups, never a crash, and "No results" when empty. *Task 6 tests these.*
5. **Home on a fresh database, in the off-season and on a day with no games.** Each section shows its own empty text, and nothing blocks the UI thread. *Task 7 tests these.*

---

### Task 1: Image cache (Core)

**Files:**
- Create: `src/Pivot.Core/Images/ImageCache.cs`, `src/Pivot.Core/Images/ImageKeys.cs`
- Test: `tests/Pivot.Core.Tests/ImageCacheTests.cs`

**Interfaces:**
- Produces:
  - `public enum ImageKind { Team, Player }`
  - `public readonly record struct ImageKey(ImageKind Kind, int Id)`
  - `public static class ImageKeys`, with:
    - `ImageKey? Logo(int teamId, string season)`: null for Seattle seasons;
    - `ImageKey Headshot(int playerId)`;
    - `Uri UrlFor(ImageKey key)`.
  - `public sealed class ImageCache(HttpMessageHandler handler, string root, TimeProvider? time = null, TimeSpan? minInterval = null)`, with:
    - `string? CachedPath(ImageKey key)`: a synchronous, disk-only check. It returns the file path when the image is cached and valid.
    - `Task<string?> GetAsync(ImageKey key, CancellationToken ct)`: returns the path, or null when the image is missing or the download failed.
- Behaviour: everything in Global Constraints under Image cache, Missing headshots and Image pacing. A minimal sanity check decides whether a cached file is corrupt:
  - SVG: the text contains `<svg`;
  - PNG: the file starts with the 8-byte PNG signature.

  A corrupt file is deleted, and the image is then treated as not cached.

- [ ] **Step 1: Write the failing tests.** Use a fake `HttpMessageHandler` and a temp root.
  - `Logo_url_and_seattle_exception`: 1610612738 in 2025-26 gives the logo URL. 1610612760 in 2007-08 gives null, and in 2008-09 gives the OKC URL.
  - `Downloads_once_and_reuses_the_file`: two sequential `GetAsync` calls make one request and return the same path. `CachedPath` returns it afterwards.
  - `Concurrent_requests_share_one_download`: two parallel `GetAsync` calls for one key make one request.
  - `Downloads_are_paced`: three different keys with a fake clock give request start times at least 250 ms apart.
  - `Silhouette_counts_as_missing`: id 0 and id 7 return the same bytes. `GetAsync(7)` is null and `7.missing` exists. A second call within 30 days makes no request. After 30 days it retries.
  - `Not_found_counts_as_missing`: a 404 behaves the same way.
  - `Server_errors_retry_then_give_up_for_the_session`: 503 three times then 200 succeeds. Four 503s give null, write no marker, and a second call in the same instance makes no request.
  - `Corrupt_cached_file_is_deleted`: a cached `.png` without the signature makes `CachedPath` return null and deletes the file.
  - `Write_is_atomic`: a download cancelled mid-body leaves no file at the final path.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement.** **Step 4: Run** the filtered tests, then the full suite. Expected: PASS.
- [ ] **Step 5: Commit** "Image cache for logos and headshots".

### Task 2: Image controls (App)

**Files:**
- Create: `src/Pivot.App/Controls/TeamLogo.xaml(.cs)`, `src/Pivot.App/Controls/Headshots.cs`
- Modify: `src/Pivot.App/AppServices.cs`, which registers `ImageCache` with root `%LOCALAPPDATA%\Pivot\images`.

**Interfaces:**
- Consumes: `ImageCache`, `ImageKeys` (Task 1), `TeamBrushes.Visible`.
- Produces:
  - `TeamLogo : UserControl`, with dependency properties `TeamId` (int), `Season` (string), `Abbreviation` (string) and `Size` (double, default 24).
  - `Headshots.SetPlayerId(PersonPicture, int)`: an attached property `Headshots.PlayerId` that loads the headshot into `ProfilePicture`.
- Behaviour:
  - A property change starts a load. A result applies only if the control still shows the same key, which guards against recycled rows.
  - A cached file loads at once with no fade, using `CachedPath` and then an `SvgImageSource` or `BitmapImage` from the file.
  - Otherwise the placeholder shows, and the image fades in over 150 ms when `GetAsync` returns.
  - A failure leaves the placeholder.
  - The control's `AutomationProperties.Name` is the abbreviation. The image itself is decorative.

- [ ] **Step 1: Implement both controls.** Use `DispatcherQueue` for the hand-off back to the UI thread. Load SVGs with `SvgImageSource.SetSourceAsync` from a file stream. On any load exception, delete nothing and show the placeholder.
- [ ] **Step 2: Build.** 0 warnings. Full suite passes.
- [ ] **Step 3: Commit** "TeamLogo and headshot controls".

### Task 3: Team logos everywhere

**Files:** modify these views and their code-behind:
- `StandingsPage.xaml`
- `TeamsPage.xaml`
- `TeamPage.xaml`: the header, the schedule rows' opponent, and the roster header as needed
- `GamePage.xaml`: the header and the line score team cells
- `GamesPage.xaml`: each row's two teams
- `TeamComparePage.xaml`: both headers

**Interfaces:** Consumes `TeamLogo` (Task 2).

- [ ] **Step 1:** Put a `TeamLogo` before each team abbreviation or name in the places listed, at these sizes:
  - 20 in table rows;
  - 32 in the Games list;
  - 48 in the team page header;
  - 40 in the game page header;
  - 20 in the line score.

  Keep the existing text beside the logo, and keep the column widths and screen-reader row names unchanged.
- [ ] **Step 2: Prefetch.** After a sync that changed data, start one background pass that calls `GetAsync` for the logos of the current season's 30 teams. It is paced like any other download, and its errors are ignored.
- [ ] **Step 3: Build.** 0 warnings. **Step 4: Commit** "Team logos".
- F5 check, for the report:
  - First launch online: Standings fills in its logos one by one.
  - Restart offline: every logo appears at once.
  - A 2005-06 Seattle row shows the SEA badge.

### Task 4: Player headshots

**Files:** modify these views:
- `PlayerPage.xaml`: the header picture
- `ComparePage.xaml`: the chips, and the add-box suggestions
- `MainWindow.xaml`: the current player suggestions (Task 6 later rebuilds this list and keeps the headshots)

**Interfaces:** Consumes `Headshots.PlayerId` (Task 2).

- [ ] **Step 1:** Set `Headshots.PlayerId` on the existing `PersonPicture`s. Add a 24-pixel `PersonPicture` with `Headshots.PlayerId` to each player suggestion row in the shell search and the Compare add box. The Compare chip picture keeps its colour ring.
- [ ] **Step 2: Build.** 0 warnings. **Step 3: Commit** "Player headshots".
- F5 check, for the report:
  - LeBron James shows his photo.
  - A 1997 bench player with no photo shows initials.
  - Scrolling a long suggestion list never shows the wrong face.

### Task 5: Team colour washes

**Files:**
- Create: `src/Pivot.Core/Teams/TeamWash.cs`, `tests/Pivot.Core.Tests/TeamWashTests.cs`, `src/Pivot.App/Controls/TeamWashLayer.cs`
- Modify: `TeamPage.xaml(.cs)`, `GamePage.xaml(.cs)`

**Interfaces:**
- Produces:
  - `public readonly record struct WashStop(double Offset, Rgb Color, double Alpha)`
  - `public static class TeamWash`, with:
    - `IReadOnlyList<WashStop> ForTeam(int teamId, string season, bool dark)`: two stops, (0, colour, α) and (0.6, colour, 0).
    - `IReadOnlyList<WashStop> ForGame(int homeId, int awayId, string season, bool dark)`: four stops, (0, away, α), (0.45, away, 0), (0.55, home, 0) and (1, home, α).
    - `double Alpha(Rgb color, bool dark)`: the theme's maximum opacity, lowered in steps of 0.01 until text contrast against the blend is at least 4.5. It never drops below 0.
    - `Rgb Blend(Rgb over, double alpha, Rgb background)`
  - `TeamWashLayer : Grid`, placed as the first child behind each page's content. It has `SetTeam(teamId, season)` and `SetGame(homeId, awayId, season)`.
    - It builds a `LinearGradientBrush`, horizontal for games and diagonal from the top-left for teams. When transparency effects are off or Mica isn't supported, it uses a flat tint instead (Global Constraints).
    - It redraws on `ActualThemeChanged` and on `UISettings.AdvancedEffectsEnabledChanged`, dispatched to the UI thread.
    - It sets `IsHitTestVisible="False"`.
- [ ] **Step 1: Write the failing tests:**
  - `Every_team_keeps_text_readable_in_both_themes`: all 30 teams, plus Seattle in 2005-06, in both themes. The contrast of text against `Blend(colour, Alpha, background)` is at least 4.5.
  - `Alpha_is_the_theme_maximum_when_contrast_allows`: Boston gives 0.16 in dark and 0.10 in light.
  - `Game_wash_runs_away_left_home_right`: the stop offsets and colours follow the `ForGame` pairing.
  - `Blend_is_linear_per_channel`.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement** Core. **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: App.**
  - Add `TeamWashLayer` behind the Team and Game pages. It spans the full page, including under the header and the scroll area.
  - Set it whenever the team or game loads. It is cleared, with no wash, while loading or not found.
- [ ] **Step 6: Build.** 0 warnings. **Step 7: Commit** "Team colour washes".
- F5 check, for the report:
  - The Celtics page has a soft green glow from the top-left.
  - A Lakers–Celtics game has purple from the left (away) and green from the right.
  - Turning off Settings › Personalization › Colors › Transparency effects gives a flat tint.
  - Text stays readable in light and dark.

### Task 6: Global search

**Files:**
- Create: `src/Pivot.Core/Search/SearchService.cs`, `tests/Pivot.Core.Tests/SearchServiceTests.cs`
- Modify: `src/Pivot.Core/Data/PivotDb.cs` (team and game lookups), `src/Pivot.App/MainWindow.xaml(.cs)`

**Interfaces:**
- Produces:
  - `public abstract record SearchResult`, with these subtypes:
    - `TeamResult(int TeamId, string Season, string Name, string Abbreviation)`, which navigates to `Team` with `new TeamRef(TeamId, Season)`;
    - `GameResult(string GameId, DateOnly Date, string AwayAbbr, int? AwayPts, string HomeAbbr, int? HomePts, string Status)`, which navigates to `Game`;
    - `DayResult(DateOnly Date, int GameCount)`, which navigates to `Games` with that day;
    - `PlayerResult(Player Player)`, which navigates to `Player`.
  - `public sealed record SearchGroup(string Title, IReadOnlyList<SearchResult> Items)`, where the titles are "Teams", "Games" and "Players".
  - `public static IReadOnlyList<SearchGroup> SearchService.Search(PivotDb db, string text, DateOnly today)`. Empty groups are left out.
  - `PivotDb.GetTeamNames()`: every (team id, season, city, name, abbreviation) row of `team_seasons`, read once.
  - `PivotDb.GetGamesBetween(int teamA, int teamB, int limit)`: newest first, with scores or a status.
- Matching rules:
  - **Teams:** match on abbreviation (exact, case-insensitive), the full display name, the nickname (last word or words of the name) and the city, using a prefix or whole-word match.
    - The current franchise name ranks first.
    - A historical name, such as "SuperSonics" or "New Jersey Nets", returns that franchise with the last season it used that name.
    - "LA" returns both the Clippers and the Lakers.
  - **Games:**
    - When the text resolves to two distinct teams, split on whitespace, "vs", "v", "@", "at" or "-", the result is their last 5 meetings.
    - When the text parses as a date, a `DayResult` is returned when that day has games. Accepted forms:
      - `yyyy-MM-dd`;
      - `M/d` and `M/d/yyyy`;
      - `d MMM` and `MMM d`, in the invariant culture, with the year of the most recent such date not after today plus 7 days;
      - the words "today", "yesterday" and "tomorrow".
  - **Players:** the existing `SearchPlayers`, limited to 6.
  - Fewer than 2 characters gives no groups. Nothing found gives the placeholder suggestion "No results".
- [ ] **Step 1: Write the failing tests.** Build a temp database with team seasons, including Seattle and New Jersey and both Los Angeles teams, plus games and players.
  - `Abbreviation_and_nickname_find_the_team`
  - `LA_returns_both_Los_Angeles_teams`
  - `Historical_name_returns_its_last_season`
  - `Two_teams_return_their_latest_meetings`, covering "lakers celtics", "LAL @ BOS" and "celtics vs lakers"
  - `Dates_return_the_day_when_it_has_games`, covering "dec 19", "12/19", "2026-12-19", "today" and "tomorrow"
  - `Date_without_games_returns_nothing_for_games`
  - `One_character_returns_nothing`
  - `Groups_are_capped_and_ordered`
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement.** **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Shell.**
  - The AutoSuggestBox runs `Search` off the UI thread on each user edit, and keeps only the newest result.
  - It shows the groups with non-selectable header rows.
  - Each row has an icon or picture: a 20-pixel `TeamLogo` for teams, a calendar glyph for days, a game glyph with both logos for games, and a `PersonPicture` with `Headshots.PlayerId` (Task 4) for players.
  - Choosing a row navigates. Enter picks the first selectable row.
  - Each row's screen-reader name is its text plus its kind.
- [ ] **Step 6: Build.** 0 warnings. **Step 7: Commit** "Search players, teams and games".

### Task 7: Home page

**Files:**
- Create: `src/Pivot.Core/ViewModels/HomeViewModel.cs`, `tests/Pivot.Core.Tests/HomeViewModelTests.cs`, `src/Pivot.App/Views/HomePage.xaml(.cs)`
- Modify: `Navigator.cs` (`"Home"` goes to `HomePage`), `AppServices.cs`

**Interfaces:**
- Produces:
  - `HomeViewModel(Func<PivotDb> openDb, Action<Action>? dispatch, GameDetailsService details, Func<DateOnly> today)`. It has:
    - `ResultsDate` (`DateOnly?`) and `Results` (`IReadOnlyList<GameListItem>`): the latest day up to today with at least one finished game, in the Games page's row shape, sparkline included.
    - `Today` (`IReadOnlyList<GameListItem>`): today's games when today is not the results day, with tip-off times or "Live".
    - `Saved` (`IReadOnlyList<SavedItem>`): the newest 5.
    - `East` and `West` (`IReadOnlyList<StandingRowVm>`): the top 6 of the newest season that has standings.
    - Per-section empty texts: "No recent games", "No saved comparisons yet" and "Standings appear after the first sync".
    - `Load()` and `Refresh()`. The page calls `Refresh` on `SyncCompleted`.
  - Sparklines: after a load, for the results games with no cached flow that aren't marked unavailable, fetch flows one at a time through `GameDetailsService` in the background, at most 15 games. Each finished flow updates its row through `dispatch`, so the page updates progressively. A newer `Load` cancels the pass.
- Layout, using `ResponsiveColumns` with LeftFraction 0.6:
  - Left column: "Latest results — {d MMM}", then a "Today" list when there is one.
  - Right column: the standings snapshot, with two small tables titled "East" and "West" that have rank, logo, team and W-L. Below it are the saved comparisons.
  - Rows open the Game, Team or saved comparison. Each section has a "See all" link to Games, Standings or Saved.
- [ ] **Step 1: Write the failing tests:**
  - `Results_are_the_latest_day_with_finished_games`, where today's games are only scheduled
  - `Today_lists_scheduled_games_with_times`
  - `Fresh_database_shows_every_empty_text`
  - `Standings_snapshot_is_top_six_per_conference`
  - `Saved_is_newest_five`
  - `Missing_flows_are_fetched_one_at_a_time_and_fill_rows`, using a fake client
  - `Unplayed_and_unavailable_games_are_never_fetched`
  - `Newer_load_cancels_the_flow_pass`
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement.** **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: HomePage.**
  - Build the layout above in `PageColumn` and `ResponsiveColumns`, reusing the Games row template (copy it or move it to a shared resource) and `TeamLogo`.
  - Attach `SyncCompleted` on Loaded and detach it on Unloaded, as other pages do.
  - Remove the Home case from `PlaceholderPage` if it has one.
- [ ] **Step 6: Build.** 0 warnings. **Step 7: Commit** "Home page".

### Task 8: Polish and Plan 5 carry-overs

**Files:**
- `src/Pivot.Core/Stats/StatFormat.cs` and `src/Pivot.App/Views/CompareRows.cs` (signed bars)
- `src/Pivot.Core/Data/PivotDb.cs` and `TeamViewModel.cs` / `TeamPage.xaml` (upcoming games)
- `src/Pivot.Core/Sync/SyncService.cs` (stale schedule rows, scheduled team names)
- `src/Pivot.App/AppServices.cs`, `PlayerViewModel.cs` and `CompareViewModel.cs` (league averages cache)
- `src/Pivot.App/Navigator.cs` and the `IPageState` pages (scroll restore)
- Tests in the matching test files

**Interfaces and behaviour:**
- **Signed bars:**
  - `StatFormat.IsSigned(key)` is true for "rTS%" and "PLUS_MINUS".
  - `BarFractions` for signed keys gives values in [−1, 1], scaled by the largest absolute value.
  - Compare draws signed bars from a centre zero line, to the right when positive and to the left when negative.
- **Upcoming games on the team Schedule tab:**
  - `PivotDb.GetUpcomingTeamGames(teamId, season)` returns unplayed games, with no score, oldest first.
  - The Schedule tab lists them after the results under an "Upcoming" header, showing the date, opponent and the tip-off time or status (`GameStatusText.Unplayed`).
  - Records, splits and trends stay played-only.
- **Stale schedule rows:** after a schedule fetch that returned at least one game, delete that season's games that have no score, a non-null `status`, and an id missing from the fetch, together with their `pbp_cache` and `game_details` rows if any.
- **Scheduled team names:**
  - The schedule mapper also yields (teamId, season, city, name, tricode) from `homeTeam` and `awayTeam`.
  - Sync inserts them into `team_seasons` only when that (team, season) row is missing, and never overwrites a row the game logs wrote.
- **League averages cache:**
  - `LeagueAveragesCache` (Core) has `Get(Func<PivotDb>)`, which computes once and is thread-safe, and `Invalidate()`.
  - It is registered as a singleton, and `ShellViewModel.SyncCompleted` invalidates it.
  - `PlayerViewModel` and `CompareViewModel` use it instead of calling `GetLeagueAverages` themselves.
  - Its first computation runs off the UI thread: both VMs start it in their existing background work, or warm it after startup.
- **Centred Game page score (owner's request, 2026-12-20):**
  - The Game page header block (away team, the score, home team, and the status line under it) is centred horizontally in its column at every window width. Today it sits left-aligned.
  - This covers `AwayScoreText`/`HomeScoreText` and their container in `GamePage.xaml`, and the Task 3 logos once they are there.
  - The two team sides stay mirrored around the score, so the score sits exactly in the middle.
  - Nothing else on the page moves: the line score, the box score and the columns keep their current alignment.
- **Scroll restore:**
  - The `IPageState` state of Standings, Team, Player and Games also stores the main ScrollViewer's vertical offset.
  - `RestoreState` applies it after the content's first layout, using `ChangeView` with animation disabled.

- [ ] **Step 1: Write the failing Core tests:**
  - `Signed_bar_fractions_span_minus_one_to_one`
  - `Upcoming_team_games_are_unplayed_oldest_first`
  - `Stale_unscored_schedule_rows_are_removed_on_refetch`
  - `Scheduled_team_names_fill_only_missing_rows`
  - `League_averages_cache_computes_once_until_invalidated`
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement** Core. **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: App:** signed bars, the centred Game page score, the Upcoming section, the cache registration and invalidation, and scroll restore.
- [ ] **Step 6: Build.** 0 warnings. **Step 7: Commit** "Polish: signed bars, upcoming games, schedule clean-up, league cache, scroll restore".
- F5 check, for the report:
  - Two below-average shooters in Compare show left-pointing rTS% bars.
  - The Celtics Schedule tab lists tonight's game under Upcoming.
  - Going Back to a long Standings list returns to the same scroll position.

## Notes on choices

- **Logos come before headshots,** as the owner asked. Tasks 3 and 5 depend only on logos.
- **Images use their own pacer, not the stats client's.**
  - The spec says images go "through the same paced client rules". This plan keeps the rules: one at a time, a minimum interval, the same retries and backoff.
  - It uses a shorter interval (250 ms rather than 700 ms), because these are static CDN files on a different host from stats.nba.com. A first Standings visit then fills in under 10 seconds rather than about 21.
- **Seattle is the only historical logo exception.** The CDN has only current franchise logos, and Seattle is the only relocated team whose id now belongs to a team with a different identity in the app's colours (`TeamColors` already treats it specially). Other relocations show the current franchise logo, matching how the palette works today.
- **Missing headshots are detected by bytes.** NBA.com answers HTTP 200 with a generic silhouette for unknown ids, as checked on 2026-12-20, so a status code alone can't tell a missing headshot apart.
- **Home fetches sparklines for the latest results.** The spec leaves pre-fetching to the builder. Fetching at most 15 games, only while Home is open and paced like other play-by-play, gives Home its sparklines without a nightly job.
- **"Visual polish" is bounded.** It covers the items from the Plan 5 final review and the schedule fix that a person would notice: signed rTS% bars, upcoming team games, scroll restore. Two invisible ones are included because they are cheap: the league-averages cache and the stale schedule rows. Anything broader would need its own owner review.
- **Search date years:** "dec 19" means the most recent 19 December not later than a week from today. That covers "next Friday's games" and last week's results without guessing far into the future.
