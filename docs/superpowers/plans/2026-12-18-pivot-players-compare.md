# Pivot — Plan 2: Players and Compare

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Compare up to 4 players in three modes (this season, head-to-head, career) on one screen, save comparisons, and open a page for any player, all from the local database that Plan 1 syncs.

**Architecture:** Builds on Plan 1. Every number is calculated in `Pivot.Core`, from the player game lines already in SQLite: totals, per game, per 36, advanced stats, head-to-head games and career by age. That code is plain C# with xUnit tests. Player bios (birth date, position, height) are the only new network data: they are fetched on demand through the existing paced `NbaStatsClient` and cached in SQLite, the same "fetch on demand, keep it" pattern the design uses for play-by-play. Charts are a small line-chart control in the app; the geometry is calculated in Core so it can be tested. No new chart library.

**Tech Stack:** C# / .NET 10, WinUI 3 (Windows App SDK 2.7.2), CommunityToolkit.Mvvm 8.4.2, Microsoft.Data.Sqlite, xUnit. Same as Plan 1; nothing new.

**Spec:** `docs/superpowers/specs/2026-12-17-pivot-design.md` (§6 Compare, Player page, Navigation). Plan 1: `docs/superpowers/plans/2026-12-17-pivot-foundation.md`.

**Later plans (not in this one):** Plan 3 covers game pages (box score, play-by-play on demand, game-flow graph). Head-to-head game rows here become links once it lands. Plan 4 covers team pages. Plan 5 covers Home, global search for teams and games, visual polish, and **team logos and player headshots** (see the spec's roadmap). This plan leaves room for headshots: player chips use `PersonPicture`, which shows initials now and takes a picture later.

## Running things

- `dotnet` may not be on PATH in agent shells: use `"C:\Program Files\dotnet\dotnet.exe"` and set `DOTNET_CLI_TELEMETRY_OPTOUT=1`.
- Tests: `dotnet test tests/Pivot.Core.Tests --filter <ClassName>`, and the full suite before each commit.
- App build: `dotnet build src/Pivot.App -p:Platform=x64` must stay at **0 warnings**. Agents can't launch the app, so every UI task ends with a short F5 checklist for the human.

## Global Constraints

- Up to **4** players in a comparison. The players stay the same when you switch modes.
- Modes: **This season**, **Head-to-head**, **Career**. The last-used mode is remembered between launches.
- Stat views: **Per game**, **Per 36**, **Totals**. Advanced stats shown by default: **TS%, eFG%, USG%, AST/TO**.
- Formulas, exactly:
  - TS% = PTS / (2 × (FGA + 0.44 × FTA))
  - eFG% = (FGM + 0.5 × FG3M) / FGA
  - USG% = 100 × (FGA + 0.44 × FTA + TOV) × (TeamMIN / 5) / (MIN × (TmFGA + 0.44 × TmFTA + TmTOV)), where TeamMIN is the sum of the minutes of the player's team in those games
  - AST/TO = AST / TOV
  - Per 36 = total × 36 / MIN
- A ratio with a zero denominator is **null** and shows as "—", never NaN or ∞.
- Age in a season = the player's age on **1 February** of the season's end year (for 2025-26, 1 Feb 2026).
- Data covers **1996-97 onward** only. A player whose `FromYear` is before 1996 shows the note "Career stats from 1996-97 on" wherever career totals or the career chart appear.
- Views read SQLite only. The one network call is the player bio (`commonplayerinfo?PlayerID={id}`), made through the shared `INbaStatsClient` singleton so the ≥700 ms pacing covers it and sync together. A bio is cached and refetched only when its cache is more than **30 days** old.
- A `PivotDb` is never shared across threads. Each consumer opens its own through `Func<PivotDb>`.
- View models use CommunityToolkit partial properties (`[ObservableProperty] public partial T X { get; set; }`), as in `ShellViewModel`.
- Free only, no new NuGet packages.

## Review Focus

1. **Traded players.** A player with lines for two teams in one season gets one combined season row. Head-to-head uses each game's own team, so a game against the player's old team counts. *(Tasks 3 and 5.)*
2. **Zero minutes or zero attempts.** DNP lines (MIN 0), players with no FGA, and no turnovers make per 36, TS%, eFG% and AST/TO null ("—"), never NaN or a crash. *(Task 3.)*
3. **Careers before 1996-97, and missing birth dates.** Career totals carry the "from 1996-97" note. If a bio can't be fetched (offline, 404, bad date), the career chart falls back to "season of career" on the x-axis for everyone and says why. *(Tasks 4 and 5.)*
4. **Players who never met.** Teammates for their whole careers, or careers that didn't overlap, give an empty head-to-head with the message "These players never faced each other". *(Task 5.)*
5. **Bad picks.** Adding the same player twice, a 5th player, or an id that isn't in `players` changes nothing and returns false. Removing everyone leaves an empty Compare with a "Pick players to compare" prompt. *(Task 6.)*

---

### Task 1: Schema version 2 and new local storage

**Files:**
- Modify: `src/Pivot.Core/Data/PivotDb.cs`, `src/Pivot.Core/Data/Records.cs`
- Create: `src/Pivot.Core/Data/Migrations.cs` (version-stepped migrations, each an embedded SQL resource)
- Create: `src/Pivot.Core/Data/Migrations/002_players_compare.sql` (embedded resource)
- Test: `tests/Pivot.Core.Tests/MigrationTests.cs`, `tests/Pivot.Core.Tests/LocalStoreTests.cs`

**Interfaces:**
- Produces:
  - Records: `PlayerBio(int PlayerId, DateOnly? BirthDate, string Position, string Height, string Weight, string College, string Country, int? DraftYear, int? DraftRound, int? DraftNumber, DateTimeOffset FetchedAt)`, `SavedComparison(long Id, string Name, IReadOnlyList<int> PlayerIds, string Mode, DateTimeOffset CreatedAt)`
  - `PivotDb`: `int SchemaVersion { get; }`, `PlayerBio? GetPlayerBio(int playerId)`, `void UpsertPlayerBio(PlayerBio bio)`, `string? GetSetting(string key)`, `void SetSetting(string key, string value)`, `long SaveComparison(string name, IReadOnlyList<int> playerIds, string mode, DateTimeOffset createdAt)`, `IReadOnlyList<SavedComparison> GetSavedComparisons()` (newest first), `void DeleteSavedComparison(long id)`
  - Tables: `player_bios` (key `player_id`), `settings` (key `key`), `saved_comparisons` (`id INTEGER PRIMARY KEY AUTOINCREMENT`, `player_ids` stored as comma-separated ids in order).

- [ ] **Step 1: Write the failing tests.**
  - `Migrate_upgrades_version_1_database_and_keeps_data`: create a database with Plan 1's `Schema.sql` only and `schema_version` = 1 (call a test helper that runs just that), insert a player and a standings row, then call `Migrate()`. `SchemaVersion == 2`, the new tables exist, and the old rows are still there.
  - `Migrate_is_idempotent_at_version_2`: calling `Migrate()` twice leaves `SchemaVersion == 2` and one `schema_version` row.
  - `Failed_migration_rolls_back`: a migration list with a broken step 3 (inject one through an internal overload) leaves `SchemaVersion == 2` and throws.
  - `Bio_round_trips_with_null_birth_date`, `Setting_overwrites`, `Saved_comparison_keeps_player_order_and_lists_newest_first`, `Delete_saved_comparison`.
- [ ] **Step 2:** Run `--filter "MigrationTests|LocalStoreTests"`. Expected: FAIL (compile).
- [ ] **Step 3: Implement.** `Migrate()` keeps running `Schema.sql` (version 1, all `IF NOT EXISTS`), then reads `schema_version` and applies each later step in order, each in its own transaction that also sets `schema_version` to that step's number. `Migrations.All` is `(int Version, string ResourceName)[]` with one entry: `(2, "002_players_compare.sql")`. Look embedded resources up by exact name, not `EndsWith`.
- [ ] **Step 4:** Run the same filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Schema v2: migrations, player bios, settings, saved comparisons"`

### Task 2: Player queries

**Files:**
- Modify: `src/Pivot.Core/Data/PivotDb.cs`, `src/Pivot.Core/Data/Records.cs`
- Test: `tests/Pivot.Core.Tests/PlayerQueryTests.cs`

**Interfaces:**
- Consumes: Plan 1 tables `players`, `games`, `player_game_lines`, `team_game_lines`, `team_seasons`.
- Produces:
  - `record PlayerGameRow(PlayerGameLine Line, string Season, string SeasonType, DateOnly Date, int OpponentTeamId, bool IsHome, bool Won, int TeamFga, int TeamFta, int TeamTov, double TeamMin)`. TeamMin is the sum of `min` over the player's team's lines in that game.
  - `PivotDb.SearchPlayers(string text, int limit) -> IReadOnlyList<Player>`: case-insensitive match on any part of the name. Names that start with the text come first, then the most recent `ToYear`, then name. Blank text gives an empty list.
  - `PivotDb.GetPlayer(int playerId) -> Player?`
  - `PivotDb.GetPlayerGames(int playerId) -> IReadOnlyList<PlayerGameRow>`: oldest first, all seasons and both season types, one query with joins (no query per game).
  - `PivotDb.GetGamesWithAll(IReadOnlyList<int> playerIds) -> IReadOnlyList<PlayerGameRow>`: rows for those players, only in games where every one of them has a line. Oldest first.

- [ ] **Step 1: Write the failing tests** (seed with a small helper: 2 seasons, 3 teams, 4 players, one traded mid-season)
  - `Search_prefix_matches_first_then_recent`: "jam" returns "James Harden" before "LeBron James" if Harden's name starts with the text. Blank text returns nothing.
  - `Player_games_carry_opponent_home_and_result`: a game where the player's team is away and lost gives `IsHome == false`, `Won == false` and the right `OpponentTeamId`.
  - `Team_totals_and_minutes_sum_the_teams_lines`: `TeamFga`, `TeamFta` and `TeamTov` match that team's `team_game_lines`. `TeamMin` equals the sum of its players' `min`.
  - `Traded_player_has_both_teams_in_one_season` *(Review Focus 1)*.
  - `Games_with_all_returns_only_shared_games`.
- [ ] **Step 2:** Run `--filter PlayerQueryTests`. Expected: FAIL.
- [ ] **Step 3: Implement** with parameterised SQL. Add `CREATE INDEX IF NOT EXISTS ix_player_game_lines_game ON player_game_lines(game_id)` to `002_players_compare.sql` (Task 1's file), because the team-minutes join needs it.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Player search, game logs and shared-game queries"`

### Task 3: Stats engine

**Files:**
- Create: `src/Pivot.Core/Stats/StatTotals.cs`, `src/Pivot.Core/Stats/StatView.cs`, `src/Pivot.Core/Stats/Ages.cs`
- Test: `tests/Pivot.Core.Tests/StatsTests.cs`

**Interfaces:**
- Consumes: `PlayerGameRow` (Task 2).
- Produces:
  - `enum StatView { PerGame, Per36, Totals }`
  - `sealed record StatTotals(int Games, double Min, int Pts, int Reb, int Oreb, int Dreb, int Ast, int Stl, int Blk, int Tov, int Pf, int Fgm, int Fga, int Fg3m, int Fg3a, int Ftm, int Fta, int PlusMinus, int TeamFga, int TeamFta, int TeamTov, double TeamMin)` with:
    - `static StatTotals From(IEnumerable<PlayerGameRow> rows)`. `Games` counts rows with `Min > 0`.
    - `double? Value(string stat, StatView view)` for stat keys `"PTS","REB","OREB","DREB","AST","STL","BLK","TOV","PF","FGM","FGA","FG3M","FG3A","FTM","FTA","MIN","PLUS_MINUS"`
    - `double? TsPct`, `double? EfgPct`, `double? UsgPct`, `double? AstTo`, `double? FgPct`, `double? Fg3Pct`, `double? FtPct`
  - `static class Ages { int? AgeInSeason(DateOnly? birthDate, string season); }`
  - `static class StatKeys { IReadOnlyList<string> Basic; IReadOnlyList<string> Advanced; bool LowerIsBetter(string key); }`. Advanced keys are `"TS%","EFG%","USG%","AST/TO"`. Lower is better for `TOV` and `PF`.

- [ ] **Step 1: Write the failing tests** (build rows by hand, with numbers you can check on paper)
  - `Per_game_divides_by_games_played_excluding_dnps` *(Review Focus 2)*.
  - `Per_36_uses_minutes`: 720 MIN and 400 PTS give 20.0.
  - `Ts_efg_usg_ast_to_match_formulas`: one set of totals checked against the Global Constraints formulas to 3 decimals.
  - `Zero_denominators_are_null` *(Review Focus 2)*: MIN 0 makes per 36 null, FGA 0 and FTA 0 make TS% null, TOV 0 makes AST/TO null. Nothing is NaN.
  - `Age_is_taken_on_february_first`: born 1984-12-30 is 21 in "2005-06" (21 on 1 Feb 2006). Born 1985-02-02 is 20 in "2005-06". A null birth date gives null.
- [ ] **Step 2:** Run `--filter StatsTests`. Expected: FAIL.
- [ ] **Step 3: Implement.** Pure functions, no I/O.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Stats engine: totals, per game, per 36, advanced, ages"`

### Task 4: Player bios on demand

**Files:**
- Create: `src/Pivot.Core/Players/PlayerBioService.cs`
- Modify: `src/Pivot.Core/Nba/Mappers.cs` (add `FromCommonPlayerInfo`)
- Create fixture: `tests/Pivot.Core.Tests/Fixtures/commonplayerinfo.json`. Capture a real response for player 2544 if NBA.com is reachable. Otherwise write it from nba_api's documented `CommonPlayerInfo` columns and say so in the report.
- Test: `tests/Pivot.Core.Tests/PlayerBioServiceTests.cs` (reuse `FakeStatsClient`)

**Interfaces:**
- Consumes: `INbaStatsClient`, `PivotDb.GetPlayerBio` / `UpsertPlayerBio` (Task 1).
- Produces:
  - `Mappers.FromCommonPlayerInfo(StatsTable t, DateTimeOffset fetchedAt) -> PlayerBio?`. Columns: `PERSON_ID`, `BIRTHDATE` (e.g. `"1984-12-30T00:00:00"`; anything unparsable becomes a null `BirthDate`, not an error), `POSITION`, `HEIGHT`, `WEIGHT`, `SCHOOL` → College, `COUNTRY`, `DRAFT_YEAR`, `DRAFT_ROUND`, `DRAFT_NUMBER` ("Undrafted" or non-numeric → null). Zero rows give null.
  - `sealed class PlayerBioService(INbaStatsClient client, Func<PivotDb> openDb, TimeProvider? time = null) { Task<PlayerBio?> GetAsync(int playerId, CancellationToken ct); }`. Returns the cached bio when it is 30 days old or less. Otherwise it fetches `commonplayerinfo` with `LeagueID=00, PlayerID={id}`, stores the result and returns it. On any failure except cancellation it returns the cached bio (even a stale one) or null, and never throws. Two concurrent calls for the same player make one request.

- [ ] **Step 1: Write the failing tests:** `Fresh_cache_makes_no_request`, `Stale_cache_refetches`, `Offline_returns_stale_cache`, `Offline_without_cache_returns_null` *(Review Focus 3)*, `Bad_birthdate_becomes_null`, `Concurrent_calls_share_one_request`, `Undrafted_is_null`.
- [ ] **Step 2:** Run `--filter "PlayerBioServiceTests|MapperTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** Keep a `ConcurrentDictionary<int, Task<PlayerBio?>>` of in-flight requests. Open the database only around the read and the write, never across the network wait.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Player bios fetched on demand and cached"`

### Task 5: Comparison calculations

**Files:**
- Create: `src/Pivot.Core/Compare/Comparisons.cs`, `src/Pivot.Core/Compare/ComparisonModels.cs`
- Test: `tests/Pivot.Core.Tests/ComparisonsTests.cs`

**Interfaces:**
- Consumes: `PlayerGameRow` (Task 2), `StatTotals`, `StatView`, `StatKeys`, `Ages` (Task 3), `PlayerBio` (Task 1).
- Produces (all pure, in `Pivot.Core.Compare`):
  - `record ComparedPlayer(int PlayerId, string Name, int FromYear, IReadOnlyList<PlayerGameRow> Games, DateOnly? BirthDate)`
  - `record StatRow(string Key, IReadOnlyList<double?> Values, IReadOnlyList<int> LeaderIndexes)`. Leaders are the indexes of the best non-null value: highest, or lowest for `StatKeys.LowerIsBetter`, with all tied indexes included. No leader if fewer than 2 values are non-null.
  - `record Series(int PlayerId, string Name, IReadOnlyList<(double X, double Y)> Points)`
  - `record SeasonResult(IReadOnlyList<StatRow> Rows, IReadOnlyList<int> GamesPlayed, IReadOnlyList<Series> LastTen)`
  - `record H2HGame(string GameId, DateOnly Date, string Season, string SeasonType, IReadOnlyList<int> TeamIds, IReadOnlyList<int?> Points)`
  - `record HeadToHeadResult(IReadOnlyList<StatRow> Rows, IReadOnlyList<H2HGame> Games)`
  - `enum CareerAxis { Age, SeasonOfCareer }`
  - `record CareerResult(IReadOnlyList<StatRow> Rows, IReadOnlyList<Series> BySeason, CareerAxis Axis, IReadOnlyList<int> PartialCareerPlayerIds)`
  - `static class Comparisons`:
    - `SeasonResult ThisSeason(IReadOnlyList<ComparedPlayer> players, string season, StatView view, string trendStat)`. Uses Regular Season games of that season. `LastTen` is each player's last 10 games of that season (both season types), x = 1..10, y = the stat.
    - `HeadToHeadResult HeadToHead(IReadOnlyList<ComparedPlayer> players, StatView view)`. A game counts when every player has a line in it and their teams are not all the same. Both season types count. The rows use only those games.
    - `CareerResult Career(IReadOnlyList<ComparedPlayer> players, StatView view, string seasonType, string chartStat)`. `BySeason` has one point per season the player has games in, y = per-game value of `chartStat`, x = age (`Ages.AgeInSeason`). If any player lacks a birth date, x = season of career (1, 2, 3…) for everyone and `Axis = SeasonOfCareer`. `PartialCareerPlayerIds` lists players whose `FromYear < 1996`.
  - Row order: `StatKeys.Basic`, then `"FG%","3P%","FT%"`, then `StatKeys.Advanced`. Advanced and percentage rows ignore `view`.

- [ ] **Step 1: Write the failing tests:**
  - `This_season_combines_teams_for_traded_player` *(Review Focus 1)*.
  - `Leaders_respect_lower_is_better_and_ties`.
  - `Last_ten_is_chronological_and_capped`.
  - `H2H_counts_games_against_former_team` *(Review Focus 1)*.
  - `H2H_teammates_only_is_empty` *(Review Focus 4)*.
  - `H2H_three_players_needs_all_present_and_not_all_same_team`.
  - `Career_axis_is_age_when_all_birthdates_known`.
  - `Career_falls_back_to_season_of_career_when_a_birthdate_is_missing` *(Review Focus 3)*.
  - `Career_flags_pre_1996_players` *(Review Focus 3)*.
- [ ] **Step 2:** Run `--filter ComparisonsTests`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Season, head-to-head and career comparisons"`

### Task 6: Compare and Saved view models

**Files:**
- Create: `src/Pivot.Core/ViewModels/CompareViewModel.cs`, `src/Pivot.Core/ViewModels/SavedViewModel.cs`
- Test: `tests/Pivot.Core.Tests/CompareViewModelTests.cs`, `tests/Pivot.Core.Tests/SavedViewModelTests.cs`

**Interfaces:**
- Consumes: Tasks 1–5.
- Produces:
  - `record PlayerChip(int PlayerId, string Name, string Years)`. Years reads like "2003–2026", from `Player.FromYear`–`ToYear + 1`.
  - `partial class CompareViewModel : ObservableObject`, with ctor `(Func<PivotDb> openDb, PlayerBioService bios, Func<DateOnly> today, Action<Action>? dispatch = null)`:
    - `ObservableCollection<PlayerChip> Players`, `bool AddPlayer(int playerId)` (false for a duplicate, a 5th player or an unknown id), `void RemovePlayer(int playerId)`
    - `[ObservableProperty]` `Mode` (`"Season" | "HeadToHead" | "Career"`, default from setting `compare.mode`, otherwise "Season"; saved to that setting on every change), `View` (StatView, default PerGame), `Season` (default `Seasons.Current(today())`), `ChartStat` (default "PTS"), `CareerSeasonType` (default "Regular Season")
    - Result properties: `SeasonResult? SeasonData`, `HeadToHeadResult? H2HData`, `CareerResult? CareerData`, `bool IsEmpty`, `string? Message` (the empty and fallback messages, exact copy: "Pick players to compare", "These players never faced each other", "No games for these players in {Season}", "Career stats from 1996-97 on", "Ages unavailable — showing season of career")
    - `void Recalculate()` runs automatically after any of the properties above changes, or the player list changes. It reads with one `openDb()`, synchronously; the data for 4 players is small.
    - `Task LoadBiosAsync()` runs automatically when Mode becomes Career or a player is added in Career mode. It fetches missing bios through `PlayerBioService`, then recalculates through `dispatch`.
    - `long Save(string? name)`. The default name is the players' last names joined with " vs ". `void Load(SavedComparison saved)` replaces the players and mode.
  - `partial class SavedViewModel : ObservableObject` with ctor `(Func<PivotDb> openDb)`: `ObservableCollection<SavedItem> Items` with `record SavedItem(long Id, string Name, string PlayersText, string Mode, DateTimeOffset CreatedAt)`, `void Load()`, `void Delete(long id)`.

- [ ] **Step 1: Write the failing tests:**
  - `Add_rejects_duplicates_fifth_and_unknown` *(Review Focus 5)*.
  - `Remove_all_shows_pick_prompt` *(Review Focus 5)*.
  - `Mode_is_remembered_through_settings`: set Mode to Career, build a new VM on the same database, and Mode is Career.
  - `Switching_mode_keeps_players`.
  - `Changing_view_recalculates_values`.
  - `Career_loads_missing_bios_once_then_recalculates` (use a fake client).
  - `Save_and_load_round_trip_player_order_and_mode`.
  - `Saved_list_newest_first_and_delete`.
- [ ] **Step 2:** Run `--filter "CompareViewModelTests|SavedViewModelTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Compare and Saved view models"`

### Task 7: Line chart

**Files:**
- Create: `src/Pivot.Core/Charts/ChartLayout.cs`, `src/Pivot.App/Controls/LineChart.xaml(.cs)`, `src/Pivot.App/Controls/PlayerColors.cs`
- Test: `tests/Pivot.Core.Tests/ChartLayoutTests.cs`

**Interfaces:**
- Consumes: `Series` (Task 5).
- Produces:
  - `static class ChartLayout { (double Min, double Max, IReadOnlyList<double> Ticks) NiceAxis(double min, double max, int maxTicks); IReadOnlyList<(double X, double Y)> ToPixels(IReadOnlyList<(double X, double Y)> points, double xMin, double xMax, double yMin, double yMax, double width, double height); }`. `NiceAxis` uses 1/2/5 × 10ⁿ steps, and a flat series (min == max) widens to ±1.
  - `LineChart` control: dependency properties `Series` (IReadOnlyList<Series>), `XTitle`, `YTitle`. Up to 4 polylines with dots, in the player colours. These come from `src/Pivot.App/Controls/PlayerColors.cs`, with one fixed colour per position: #4CC2FF, #FF8C5A, #8BD46B, #D98BE8. The Compare chips and bars use the same colours. Gridlines and tick labels on both axes, a legend with player names, and a tooltip showing name, x and y when you hover a dot. It redraws when resized or when `Series` changes. Empty series show nothing; the page shows the message.

- [ ] **Step 1: Write the failing tests:** `Nice_axis_rounds_out_to_steps` (0.3–17.2 gives 0–20 with ticks 0,5,10,15,20), `Flat_series_gets_a_range`, `Pixels_flip_y_and_fill_the_box`.
- [ ] **Step 2:** Run `--filter ChartLayoutTests`. Expected: FAIL.
- [ ] **Step 3: Implement** `ChartLayout`, then the control. Draw on a `Canvas` with `Polyline`, `Ellipse` and `TextBlock`, using theme brushes so it works light and dark.
- [ ] **Step 4:** Run the tests and build the app. Expected: PASS, 0 warnings.
- [ ] **Step 5:** Commit: `"Line chart control"`

### Task 8: Compare and Saved pages, and navigation

**Files:**
- Create: `src/Pivot.App/Views/ComparePage.xaml(.cs)`, `src/Pivot.App/Views/SavedPage.xaml(.cs)`, `src/Pivot.App/Navigator.cs`
- Modify: `src/Pivot.App/MainWindow.xaml(.cs)`, `src/Pivot.App/AppServices.cs`

**Interfaces:**
- Consumes: `CompareViewModel`, `SavedViewModel` (Task 6), `LineChart` (Task 7).
- Produces: `Navigator` (registered as a singleton in `AppServices`), with `void Attach(Frame frame, NavigationView nav)` (called once by `MainWindow` after `InitializeComponent`) and `void Go(string tag, object? parameter = null)`. It navigates the Frame and selects the matching nav item without navigating twice. Tags: "Home", "Compare", "Teams", "Standings", "Games", "Saved", plus "Player", which has no nav item and takes an `int` player id. Register `PlayerBioService` and `CompareViewModel` as singletons, so the comparison survives navigation, and `SavedViewModel` as transient.

- [ ] **Step 1: Compare page.**
  - **Header:** up to 4 player chips (`PersonPicture` showing initials, name, years, a remove ×), then an "Add player" `AutoSuggestBox` that searches `SearchPlayers(text, 8)` locally as you type. A Save button opens a small dialog for the name.
  - **Mode switcher:** a `SelectorBar` with This season | Head-to-head | Career.
  - **This season:** a season `ComboBox`, a Per game | Per 36 | Totals toggle and the stat rows. Each row has the stat label and one horizontal bar per player, scaled to the row's max. The leader's value is bold in its player colour. Below the rows, a `LineChart` of the last 10 games with a PTS | REB | AST stat picker.
  - **Head-to-head:** the same rows, plus a list of the shared games (date, season type, teams, each player's points). Game links wait for Plan 3.
  - **Career:** a Regular Season | Playoffs toggle, the rows, and a `LineChart` of per-game values by age (or season of career), with a stat picker.
  - **Messages:** `Message` shows as an `InfoBar` (Informational) above the content. The empty state centres "Pick players to compare".
  - This should read like the design's sketch, not a spreadsheet: generous row height, bars instead of bare numbers, numbers in tabular figures.
- [ ] **Step 2: Saved page.** List of saved comparisons (name, players, mode, date). Clicking one calls `CompareViewModel.Load` and goes to Compare. Each has a delete button. The empty state reads "No saved comparisons yet".
- [ ] **Step 3: Navigation.** `MainWindow` uses `Navigator` for all nav items. Compare and Saved get their pages; the others keep `PlaceholderPage`.
- [ ] **Step 4:** Run the full suite and build the app. Expected: PASS, 0 warnings.
- [ ] **Step 5: F5 checklist for the human:**
  - Add LeBron James and Stephen Curry. Bars and leaders show.
  - Per 36 changes the numbers.
  - Head-to-head lists their games.
  - Career shows lines by age after a second or two.
  - Save, open Saved, open the saved comparison.
  - Restart the app: Compare opens in the last mode.
- [ ] **Step 6:** Commit: `"Compare and Saved pages with navigation"`

### Task 9: Player page and player search

**Files:**
- Create: `src/Pivot.Core/ViewModels/PlayerViewModel.cs`, `src/Pivot.App/Views/PlayerPage.xaml(.cs)`
- Modify: `src/Pivot.App/MainWindow.xaml(.cs)` (wire the shell's `AutoSuggestBox` to player search)
- Test: `tests/Pivot.Core.Tests/PlayerViewModelTests.cs`

**Interfaces:**
- Consumes: `GetPlayer`, `GetPlayerGames`, `SearchPlayers` (Task 2), `StatTotals` (Task 3), `PlayerBioService` (Task 4), `CompareViewModel.AddPlayer` and `Navigator` (Tasks 6 and 8).
- Produces: `partial class PlayerViewModel : ObservableObject`, with ctor `(Func<PivotDb> openDb, PlayerBioService bios, Func<DateOnly> today, Action<Action>? dispatch = null)`:
  - `void Load(int playerId)`, `string Name`, `string Years`, `PlayerBio? Bio`, `int? Age`
  - `StatTotals? CurrentSeason` (Regular Season totals for `Seasons.Current`, shown per game; null when there are no games)
  - `IReadOnlyList<CareerSeasonRow> Career`, with `record CareerSeasonRow(string Season, string Teams, int Games, double? Pts, double? Reb, double? Ast, double? FgPct, double? Fg3Pct, double? FtPct, double? TsPct)`, Regular Season only, newest first. A traded player's Teams reads like "BKN/PHI".
  - `IReadOnlyList<GameLogRow> GameLog` for a selectable `[ObservableProperty] string LogSeason` (default: the latest season with games), with `record GameLogRow(DateOnly Date, string Matchup, string Result, double Min, int Pts, int Reb, int Ast, int PlusMinus)`. Matchup reads like "vs BOS" or "@ BOS", from `team_seasons` abbreviations. Result reads like "W" or "L".
  - `bool PartialCareer` (FromYear < 1996)
  - `Task LoadBioAsync()`, started by `Load`. The bio fills in when it arrives; offline leaves it empty.

- [ ] **Step 1: Write the failing tests:** `Career_rows_newest_first_with_combined_teams` *(Review Focus 1)*, `Game_log_matchup_and_result`, `No_current_games_gives_null_current_season`, `Bio_arrives_later_and_age_uses_today`, `Unknown_player_loads_empty_without_throwing`.
- [ ] **Step 2:** Run `--filter PlayerViewModelTests`. Expected: FAIL.
- [ ] **Step 3: Implement the view model.** Then build `PlayerPage`:
  - A header with `PersonPicture` (initials), name, team and position, height, age and draft, plus a "Compare" button. The button adds the player and goes to Compare.
  - Current-season stat tiles (PTS, REB, AST, TS%).
  - The career table, with the "Career stats from 1996-97 on" note when needed.
  - The game log with a season `ComboBox`.
  - In `MainWindow`, the shell search box suggests players (`SearchPlayers(text, 8)`), and choosing one goes to `Navigator.Go("Player", id)`. Compare chips and head-to-head names link to the player page too.
- [ ] **Step 4:** Run the full suite and build the app. Expected: PASS, 0 warnings.
- [ ] **Step 5: F5 checklist for the human:**
  - Search "curry" in the top-left box and open Stephen Curry.
  - Bio, career table and game log show.
  - Compare takes you to Compare with him added.
  - A pre-1996 player (e.g. Michael Jordan) shows the 1996-97 note.
- [ ] **Step 6:** Commit: `"Player page and player search"`

---

## Notes on choices

- **No chart library.** The spec mentions LiveCharts2 or Win2D. Line charts are all this plan needs, and a small control avoids a dependency that has to keep up with Windows App SDK 2.x. Plan 3's game-flow graph may still want Win2D.
- **Bios on demand, not synced.** Syncing birth dates for every player since 1996 would take about 2,500 extra requests. Fetching them when a player is opened or compared costs a second the first time and nothing after.
- **USG% team minutes** come from summing the team's player minutes per game, because the team game log's `MIN` isn't stored.
