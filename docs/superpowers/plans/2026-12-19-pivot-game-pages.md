# Pivot — Plan 3: Game pages

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every game since 1996-97 gets a page with a box score (starters and bench), a game-flow graph of the score margin with scoring runs marked, and summary numbers. A Games screen lets you browse games by date.

**Architecture:** Builds on Plans 1–2.
- **Box score:** built from the local `player_game_lines` and `team_game_lines` (already synced), so it works offline.
- **Starters and positions:** fetched on demand, together with the play-by-play, the first time a game page is opened. Both are kept forever once the game is final, like player bios in Plan 2.
- **Calculations in Core:** game flow, runs, lead changes, line score, chart geometry and team colours are pure, tested code in `Pivot.Core`.
- **Drawing:** the graph and sparklines are small custom controls, the same approach as Plan 2's `LineChart`.

**Tech Stack:** C# / .NET 10, WinUI 3 (Windows App SDK 2.7.2), CommunityToolkit.Mvvm 8.4.2, Microsoft.Data.Sqlite, xUnit. Nothing new.

**Spec:** `docs/superpowers/specs/2026-12-17-pivot-design.md` (§4 data, §6 Game page, Navigation, §8 builder choices).

**Later plans (not in this one):**
- **Plan 4:** team pages, including the schedule with the sparklines this plan builds.
- **Plan 5:** Home, global search for teams and games, polish, team logos and player headshots.

## Running things

- `dotnet`: use `"C:\Program Files\dotnet\dotnet.exe"` and set `DOTNET_CLI_TELEMETRY_OPTOUT=1`.
- Tests: `dotnet test tests/Pivot.Core.Tests --filter <ClassName>`, then the full suite before each commit.
- App build: `dotnet build src/Pivot.App -p:Platform=x64` must stay at **0 warnings**.
- NBA.com can't be reached from agent shells. Fixtures for the new endpoints are written by hand from nba_api's documented response shapes, and each report says so. The human's F5 run is the real check.

## Global Constraints

- **Network:** the only new calls are `playbyplayv3` (falling back to `playbyplayv2`) and `boxscoretraditionalv3` (falling back to `boxscoretraditionalv2`).
  - Each is called with `GameID={id}` only when a game page opens.
  - All calls go through the shared `INbaStatsClient` singleton, so the ≥700 ms pacing and retries cover them.
- **Caching:** data for a game with a final score (`home_pts` and `away_pts` not null) is stored and never fetched again. A game without a final score is never cached.
- **Offline or failed fetch:**
  - The box score still shows from local data, without the starter and bench split; the players are sorted by minutes.
  - The graph area shows "Game flow needs a connection the first time you open a game".
  - Nothing throws to the UI.
- **Margin** = home points − away points. Home is drawn above zero in the home team's colour, away below zero in the away team's colour.
- **Game clock:** periods 1–4 last 720 s, each overtime 300 s. Elapsed seconds = all earlier periods + (period length − clock remaining).
- **Scoring run:** **10 or more** unanswered points by one team. The run ends when the other team scores. It is labelled "{ABBR} {n}–0 run".
- **Lead change:** the leader switches from one team to the other (passing through a tie still counts as one change).
  - Times tied counts each moment the score becomes level after the opening 0–0.
  - Largest lead is the maximum margin for each team.
- **Team colours:**
  - One primary and one secondary per franchise `team_id`, with season overrides where the franchise's look changed (Seattle through 2007-08).
  - If a team's colour has contrast below **1.5:1** against the page background for the current theme, use its secondary.
  - If the two teams' chosen colours are too close (RGB distance < 80), use the away team's secondary.
- Views read SQLite on the UI thread only for small single-game queries. A `PivotDb` is never shared across threads. Network continuations use `ConfigureAwait(false)`, and VM state changes only through `dispatch`, as in Plan 2.
- Free only, no new NuGet packages. Each result set, field or JSON property the code reads is named in the task that reads it.

## Review Focus

1. **Overtime and odd games:**
   - Periods 5+ use 300 s.
   - Quarter markers and the line score include each OT ("OT1", "OT2").
   - Games with no play-by-play data, or an empty response, show the box score and the "needs a connection / not available" message, never a crash.
   *(Tasks 3, 4, 9.)*
2. **Score fields are blank on non-scoring plays.**
   - In v3, `scoreHome`/`scoreAway` can be empty strings on non-scoring actions; the last known score carries forward.
   - In v2, `SCORE` reads like "102 - 98" with the **visitor first**, and is null on non-scoring rows.
   - Flipping home and away is the most likely bug.
   *(Task 3.)*
3. **Games not final:** today's games, or a game whose score is null locally, are shown but never cached, and are refetched next time. *(Tasks 5, 7.)*
4. **Similar or dark team colours:**
   - Two blue teams (e.g. DAL vs MIN), or black (BKN) in dark theme, stay distinguishable and visible.
   - This follows the contrast and distance rules above.
   *(Task 6.)*
5. **A game id that isn't in the local database** (a bad link, or a game not synced yet) shows "Game not found" without fetching anything. Box score players missing from `players` show their id. *(Tasks 1, 7.)*

---

### Task 1: Schema v3 and game queries

**Files:**
- Create: `src/Pivot.Core/Data/Migrations/003_games.sql` (embedded resource).
- Modify: `src/Pivot.Core/Data/Migrations.cs` (add `(3, "003_games.sql")`), `src/Pivot.Core/Data/PivotDb.cs`, `src/Pivot.Core/Data/Records.cs`.
- Test: `tests/Pivot.Core.Tests/GameQueryTests.cs`, plus a v2→v3 case in `MigrationTests.cs`.

**Interfaces:**
- Consumes: Plan 1 tables `games`, `player_game_lines`, `team_game_lines`, `team_seasons`, `players`, and the unused `pbp_cache` table (game_id, json, fetched_at).
- Produces:
  - **Table `game_starters`:** `(game_id TEXT, player_id INTEGER, team_id INTEGER, starter INTEGER, position TEXT, PRIMARY KEY (game_id, player_id))`.
  - **Table `game_details`:** `(game_id TEXT PRIMARY KEY, starters_fetched_at TEXT, flow_fetched_at TEXT, flow_unavailable INTEGER NOT NULL DEFAULT 0)`.
  - **Index:** `ix_games_date ON games(date)`.
  - **Records:**
    - `GameSummary(string GameId, string Season, string SeasonType, DateOnly Date, int HomeTeamId, string HomeAbbr, string HomeName, int? HomePts, int AwayTeamId, string AwayAbbr, string AwayName, int? AwayPts)`. Abbreviations and names come from `team_seasons` for that season; fall back to the id as text.
    - `BoxLine(PlayerGameLine Line, string Name)`.
    - `StarterInfo(int PlayerId, int TeamId, bool Starter, string Position)`.
  - **`PivotDb` methods:**
    - `GameSummary? GetGame(string gameId)`
    - `IReadOnlyList<GameSummary> GetGamesOn(DateOnly date)` (ordered by game_id)
    - `DateOnly? LatestGameDateOnOrBefore(DateOnly date)`
    - `DateOnly? AdjacentGameDate(DateOnly date, int direction)` (−1 previous, +1 next date that has games)
    - `IReadOnlyList<BoxLine> GetBoxScore(string gameId)` (both teams, ordered by team_id then MIN desc)
    - `TeamGameLine? GetTeamLine(string gameId, int teamId)`
    - `IReadOnlyList<StarterInfo> GetStarters(string gameId)`
    - `void SaveStarters(string gameId, IReadOnlyList<StarterInfo> rows, DateTimeOffset at)` (replaces in one transaction and sets `starters_fetched_at`)
    - `string? GetFlowJson(string gameId)`
    - `void SaveFlowJson(string gameId, string json, DateTimeOffset at)` (in `pbp_cache` plus `flow_fetched_at`)
    - `void MarkFlowUnavailable(string gameId, DateTimeOffset at)`
    - `GameDetailsState GetDetailsState(string gameId)`, with `record GameDetailsState(bool StartersCached, bool FlowCached, bool FlowUnavailable)`

- [ ] **Step 1: Write the failing tests.**
  - `Migrate_upgrades_v2_to_v3_and_keeps_data`.
  - `Get_game_uses_season_team_names`: a 2007-08 game with team 1610612760 shows "SEA" and "SuperSonics".
  - `Games_on_date_and_adjacent_dates_skip_empty_days`.
  - `Unknown_game_is_null` *(Review Focus 5)*.
  - `Box_score_names_fall_back_to_id` *(Review Focus 5)*.
  - `Starters_replace_and_mark_fetched`.
  - `Flow_round_trips_and_unavailable_flag`.
- [ ] **Step 2:** Run `--filter "GameQueryTests|MigrationTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** Parameterised SQL, following the existing patterns.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Schema v3: game queries, starters and flow cache"`.

### Task 2: Raw JSON from the stats client

**Files:**
- Modify: `src/Pivot.Core/Nba/NbaStatsClient.cs`, `tests/Pivot.Core.Tests/Fakes/FakeStatsClient.cs`.
- Test: `tests/Pivot.Core.Tests/NbaStatsClientTests.cs`.

**Interfaces:**
- Produces: `INbaStatsClient.GetJsonAsync(string endpoint, IReadOnlyDictionary<string,string> parameters, CancellationToken ct) -> Task<JsonElement>`.
  - It returns the cloned root and uses the same gate, pacing, headers, retries and errors as `GetAsync`.
  - Refactor so both methods share one send loop. `GetAsync` parses resultSets from the same body.
  - `FakeStatsClient` can map an endpoint to a JSON fixture for `GetJsonAsync`, and can be told to fail or delay.

- [ ] **Step 1: Write the failing tests:**
  - `Get_json_returns_root_for_v3_shape`
  - `Get_json_shares_pacing_with_get_async` (with fake time)
  - `Get_json_retries_and_throws_like_get_async`
  - `Get_json_rejects_html`
- [ ] **Step 2:** Run `--filter NbaStatsClientTests`. Expected: FAIL.
- [ ] **Step 3: Implement.** Keep every existing test passing unchanged.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Stats client: raw JSON requests for v3 endpoints"`.

### Task 3: Play-by-play and starters parsing

**Files:**
- Create: `src/Pivot.Core/Games/GameFlowParsing.cs`, `src/Pivot.Core/Games/GameModels.cs`.
- Create fixtures `tests/Pivot.Core.Tests/Fixtures/`:
  - `playbyplayv3.json` (one OT game, with blank scores on non-scoring actions)
  - `playbyplayv2.json`
  - `boxscoretraditionalv3.json`
  - `boxscoretraditionalv2.json`
- Test: `tests/Pivot.Core.Tests/GameFlowParsingTests.cs`.

**Interfaces:**
- Produces:
  - **`ScorePoint` record:** `ScorePoint(int Period, int Elapsed, string Clock, int Home, int Away)`. Clock reads like "7:42". There is one point at 0–0, Elapsed 0, then one per score change.
  - **`GameFlow` record:** `GameFlow(IReadOnlyList<ScorePoint> Points, int Periods)`.
  - **Clock and period helpers:** `static int Clock.PeriodLength(int period)`, `static int Clock.Elapsed(int period, int secondsRemaining)`, `static string Clock.PeriodLabel(int period)` ("Q1".."Q4", "OT1"…).
  - **`GameFlowParsing.FromV3`:** `FromV3(JsonElement root) -> GameFlow?`
    - Path: `game.actions[]`.
    - Fields used: `period` (int), `clock` (ISO duration like "PT07M42.00S"), `scoreHome` and `scoreAway` (strings, possibly ""), `actionNumber`.
    - Sorted by `actionNumber`, then period and clock.
    - Returns null when there are no actions.
  - **`GameFlowParsing.FromV2`:** `FromV2(StatsTable playByPlay) -> GameFlow?`
    - Result set: `PlayByPlay`.
    - Columns used: `EVENTNUM`, `PERIOD`, `PCTIMESTRING` ("7:42"), `SCORE` ("AWAY - HOME", e.g. "98 - 102", or null).
  - **`GameFlowParsing.StartersFromV3`:** `StartersFromV3(JsonElement root) -> IReadOnlyList<StarterInfo>`.
    - Path: `boxScoreTraditional.homeTeam` and `.awayTeam`, each with `teamId` and `players[]`.
    - Player fields: `personId`, and `position` (non-empty means starter).
  - **`GameFlowParsing.StartersFromV2`:** `StartersFromV2(StatsTable playerStats) -> IReadOnlyList<StarterInfo>`.
    - Result set: `PlayerStats`.
    - Columns: `PLAYER_ID`, `TEAM_ID`, `START_POSITION` ("" or null means bench).
  - **Serialisation:** `string GameFlowJson.Serialize(GameFlow)` and `GameFlow? GameFlowJson.Deserialize(string)`, using a compact format of our own: `{"periods":5,"points":[[period,elapsed,"clock",home,away],…]}`.

- [ ] **Step 1: Write the failing tests:**
  - `V3_carries_score_forward_over_blank_actions` *(Review Focus 2)*
  - `V2_score_is_visitor_first` *(Review Focus 2)*: "98 - 102" gives Home 102, Away 98.
  - `Overtime_uses_300_seconds_and_labels_ot` *(Review Focus 1)*: OT1 at 5:00 remaining has Elapsed 2880.
  - `Only_score_changes_become_points_and_first_is_zero_zero`
  - `Empty_actions_give_null` *(Review Focus 1)*
  - `Starters_from_v3_and_v2`
  - `Flow_json_round_trips`
- [ ] **Step 2:** Run `--filter GameFlowParsingTests`. Expected: FAIL.
- [ ] **Step 3: Implement.** Pure code, no I/O. Malformed individual rows are skipped, not fatal.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Parse play-by-play and starters"`.

### Task 4: Game-flow analysis

**Files:**
- Create: `src/Pivot.Core/Games/GameAnalysis.cs`.
- Test: `tests/Pivot.Core.Tests/GameAnalysisTests.cs`.

**Interfaces:**
- Consumes: `GameFlow`, `ScorePoint`, `Clock` (Task 3).
- Produces:
  - **Run:** `record Run(bool Home, int Points, int StartIndex, int EndIndex)`. Indexes point into `Points`. A run is 10 or more unanswered points.
  - **Line score:** `record LineScore(IReadOnlyList<string> PeriodLabels, IReadOnlyList<int> Home, IReadOnlyList<int> Away)`. Points scored in each period.
  - **Summary:** `record FlowSummary(int LargestHomeLead, int LargestAwayLead, int LeadChanges, int TimesTied, IReadOnlyList<Run> Runs, LineScore LineScore)`.
  - **Entry point:** `static FlowSummary GameAnalysis.Summarize(GameFlow flow)`.
  - **Sparkline:** `static IReadOnlyList<(double X, double Margin)> GameAnalysis.Sparkline(GameFlow flow, int buckets)`. X runs 0..1 across the game, and each bucket takes the margin at its end. This is used for Games list and Plan 4 sparklines.

- [ ] **Step 1: Write the failing tests** (build flows by hand):
  - `Largest_leads_per_team`.
  - `Lead_changes_count_through_ties`: home leads, tie, away leads counts 1 lead change and 1 tie.
  - `Opening_zero_zero_is_not_a_tie`.
  - `Run_of_ten_detected_and_ended_by_opponent_score`.
  - `Nine_point_spurt_is_not_a_run`.
  - `Line_score_per_period_includes_overtime` *(Review Focus 1)*.
  - `Sparkline_has_requested_buckets_and_ends_at_final_margin`.
- [ ] **Step 2:** Run `--filter GameAnalysisTests`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Game flow analysis: leads, ties, runs, line score, sparkline"`.

### Task 5: Game details on demand

**Files:**
- Create: `src/Pivot.Core/Games/GameDetailsService.cs`.
- Test: `tests/Pivot.Core.Tests/GameDetailsServiceTests.cs` (uses `FakeStatsClient`).

**Interfaces:**
- Consumes: `INbaStatsClient.GetJsonAsync`/`GetAsync` (Task 2), parsing (Task 3), the `PivotDb` flow/starters/details methods and `GetGame` (Task 1).
- Produces:
  - `record GameDetails(GameFlow? Flow, IReadOnlyList<StarterInfo> Starters, bool FlowUnavailable, bool FromNetwork)`.
  - `sealed class GameDetailsService(INbaStatsClient client, Func<PivotDb> openDb, TimeProvider? time = null)`, with one method: `Task<GameDetails> GetAsync(string gameId, CancellationToken ct)`.
  - **`GetAsync` behaviour:**
    - It returns cached data when both parts are cached, or when the flow is marked unavailable and the starters are cached.
    - Otherwise it fetches the missing parts:
      - Play-by-play: v3 first, then v2 if v3 fails or has no actions.
      - Starters: box score v3 first, then v2.
    - It stores the results only if the game is final. If both play-by-play versions return no actions for a final game, it marks the flow unavailable.
    - It never throws except on cancellation. On failure it returns whatever is cached.
    - Concurrent calls for the same game share one fetch (the same `Lazy` + `TryRemove(KeyValuePair)` pattern as `PlayerBioService`).
    - The database is opened only around reads and writes, and all awaits use `ConfigureAwait(false)` with the work started through `Task.Run`.
    - An unknown game id returns an empty `GameDetails` with no request.

- [ ] **Step 1: Write the failing tests:**
  - `Final_game_is_fetched_once_then_cached`
  - `V3_failure_falls_back_to_v2`
  - `Not_final_game_is_never_cached` *(Review Focus 3)*
  - `Empty_play_by_play_marks_unavailable_for_final_games`
  - `Offline_returns_cache_and_never_throws`
  - `Unknown_game_makes_no_request` *(Review Focus 5)*
  - `Concurrent_calls_share_one_fetch`
- [ ] **Step 2:** Run `--filter GameDetailsServiceTests`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Game details fetched on demand and cached"`.

### Task 6: Team colours

**Files:**
- Create: `src/Pivot.Core/Teams/TeamColors.cs`.
- Test: `tests/Pivot.Core.Tests/TeamColorsTests.cs`.

**Interfaces:**
- Produces:
  - **Colour type:** `readonly record struct Rgb(byte R, byte G, byte B)` with a `static Rgb Parse(string hex)` method.
  - **Palette lookup:** `static (Rgb Primary, Rgb Secondary) TeamColors.For(int teamId, string season)`. It covers all 30 franchise ids, 1610612737–1610612766.
    - Primaries: ATL #E03A3E, BOS #007A33, CLE #860038, NOP #0C2340, CHI #CE1141, DAL #00538C, DEN #0E2240, GSW #1D428A, HOU #CE1141, LAC #C8102E, LAL #552583, MIA #98002E, MIL #00471B, MIN #0C2340, BKN #000000, NYK #006BB6, ORL #0077C0, IND #002D62, PHI #006BB6, PHX #1D1160, POR #E03A3E, SAC #5A2D81, SAS #000000, OKC #007AC1, TOR #CE1141, UTA #002B5C, MEM #5D76A9, WAS #002B5C, DET #C8102E, CHA #1D1160.
    - Seattle (team 1610612760, seasons through 2007-08) uses #00653A / #FFC200.
    - Secondaries are each team's official secondary. Pick a light one (white, gold, silver and so on) wherever the primary is very dark.
    - Unknown ids fall back to #808080 / #C0C0C0.
  - **`static double TeamColors.Contrast(Rgb a, Rgb b)`:** WCAG contrast ratio.
  - **`static (Rgb Home, Rgb Away) TeamColors.ForGame(int homeId, int awayId, string season, Rgb background)`:** applies the contrast and distance rules from the Global Constraints, and is used with #FBFBFB (light) or #202020 (dark).

- [ ] **Step 1: Write the failing tests:**
  - `All_thirty_teams_have_colours`
  - `Seattle_override_through_2007_08`
  - `Black_team_switches_to_secondary_on_dark` *(Review Focus 4)*
  - `Similar_blues_switch_away_to_secondary` *(Review Focus 4)*: DAL vs MIN.
  - `Contrast_matches_known_values` (black/white = 21).
- [ ] **Step 2:** Run `--filter TeamColorsTests`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Team colours with contrast rules"`.

### Task 7: Game and Games view models

**Files:**
- Create: `src/Pivot.Core/ViewModels/GameViewModel.cs`, `src/Pivot.Core/ViewModels/GamesViewModel.cs`.
- Test: `tests/Pivot.Core.Tests/GameViewModelTests.cs`, `tests/Pivot.Core.Tests/GamesViewModelTests.cs`.

**Interfaces:**
- Consumes: Tasks 1, 3–6, and `StatFormat` (Plan 2).

**`GameViewModel`:**
- Declaration: `partial class GameViewModel : ObservableObject`, with ctor `(Func<PivotDb> openDb, GameDetailsService details, Action<Action>? dispatch = null)`.
- Members:
  - `void Load(string gameId)`
  - `GameSummary? Game`
  - `bool NotFound`
  - `string HeaderText`, like "LAL 112 – 108 BOS"
  - `string SubText`, like "Tue 4 Feb 2025 · Regular Season" or "Final/OT"
  - `IReadOnlyList<BoxTeam> Teams` (away first, then home)
  - `GameFlow? Flow`
  - `FlowSummary? Summary`
  - `bool FlowLoading`
  - `string? FlowMessage`
  - `IReadOnlyList<string> RunLabels`, like "DAL 12–0 run · Q3"
- Box score record: `record BoxTeam(int TeamId, string Abbr, string Name, bool IsHome, IReadOnlyList<BoxRow> Starters, IReadOnlyList<BoxRow> Bench, bool StartersKnown, BoxRow Totals)`.
- Box row record: `record BoxRow(int PlayerId, string Name, string Position, string Min, int Pts, int Reb, int Ast, int Stl, int Blk, int Tov, int Pf, string Fg, string Fg3, string Ft, string PlusMinus)`.
  - Min reads like "34:12". FG reads like "9-17". PlusMinus reads like "+7" or "−3".
  - The totals row has PlayerId 0 and comes from `team_game_lines`.
- Box score behaviour:
  - When starters aren't known, every player goes in `Starters`, sorted by minutes, and `StartersKnown` is false.
  - When they are known, starters are listed in position order (G, G, F, F, C as given) and the bench by minutes.
- Load behaviour:
  - `Load` builds the box score from SQLite synchronously.
  - It then sets `FlowLoading` and awaits `GameDetailsService.GetAsync`, and applies the result through `dispatch`.
  - A newer `Load` makes older results be ignored (load version).
  - The flow message reads "Game flow needs a connection the first time you open a game" when offline, or "Play-by-play isn't available for this game" when the flow is unavailable.

**`GamesViewModel`:**
- Declaration: `partial class GamesViewModel : ObservableObject`, with ctor `(Func<PivotDb> openDb, Func<DateOnly> today)`.
- Members:
  - `DateOnly Date`, defaulting to `LatestGameDateOnOrBefore(today())`
  - `IReadOnlyList<GameListItem> Games`
  - `bool HasPrevious`, `bool HasNext`
  - `void Previous()`, `void Next()`, `void GoTo(DateOnly)`
  - `string? Message` ("No games on this day" or "No games synced yet")
- Game item record: `record GameListItem(string GameId, string AwayAbbr, int? AwayPts, string HomeAbbr, int? HomePts, string Status, IReadOnlyList<(double X, double Margin)>? Sparkline)`.
  - Status is "Final", "Final/OT" (OT when the cached flow has more than 4 periods), or "Not final".
  - The sparkline comes from the cached flow only (no fetching), with 24 buckets; it is null when nothing is cached.

- [ ] **Step 1: Write the failing tests:**
  - `Box_score_without_starters_sorts_by_minutes`
  - `Box_score_with_starters_splits_starters_and_bench`
  - `Formats_minutes_shooting_and_plus_minus`
  - `Unknown_game_sets_not_found_and_fetches_nothing` *(Review Focus 5)*
  - `Flow_arrives_later_and_stale_results_are_ignored`
  - `Offline_shows_connection_message` *(Review Focus 1)*
  - `Not_final_game_shows_not_final` *(Review Focus 3)*
  - `Games_default_to_latest_date_and_step_over_empty_days`
  - `Sparkline_only_when_cached`
- [ ] **Step 2:** Run `--filter "GameViewModelTests|GamesViewModelTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Game and Games view models"`.

### Task 8: Game-flow chart and sparkline

**Files:**
- Create: `src/Pivot.Core/Charts/FlowLayout.cs`, `src/Pivot.App/Controls/GameFlowChart.xaml(.cs)`, `src/Pivot.App/Controls/Sparkline.xaml(.cs)`, `src/Pivot.App/Controls/TeamBrushes.cs`.
- Test: `tests/Pivot.Core.Tests/FlowLayoutTests.cs`.

**Interfaces:**
- Consumes: `GameFlow`, `FlowSummary`, `Run`, `Clock` (Tasks 3–4), `TeamColors` (Task 6).
- Produces:
  - **`FlowLayout.Build`:** `static FlowGeometry FlowLayout.Build(GameFlow flow, double width, double height)`.
    - Result: `record FlowGeometry(IReadOnlyList<(double X, double Y)> Steps, double ZeroY, IReadOnlyList<(double X, string Label)> PeriodMarks, double MaxAbsMargin)`.
    - Steps is a step line: the margin holds until the next score.
    - X is proportional to elapsed seconds over the game's total length.
    - Y is symmetric around ZeroY, scaled to the largest absolute margin rounded up to a multiple of 5 (at least 5).
  - **`FlowLayout.Nearest`:** `static int FlowLayout.Nearest(GameFlow flow, double x, double width)`, the index of the point at or before the pointer.
  - **`TeamBrushes.ForGame`:** `TeamBrushes.ForGame(homeId, awayId, season, ElementTheme)`. It returns the two brushes using `TeamColors.ForGame`, with the background for that theme.
  - **`GameFlowChart` control:**
    - Dependency properties: `Flow`, `Summary`, `HomeTeamId`, `AwayTeamId`, `Season`, `HomeAbbr`, `AwayAbbr`.
    - Fill above zero uses the home brush and fill below zero the away brush, both at about 70% opacity, with the line on top. Use two clipped polygons split at zero.
    - Period lines and labels mark each quarter, the zero line is drawn, and the y-axis shows ±max with each team's abbreviation on its side.
    - Each run is shaded across its time span with a small label ("DAL 12–0").
    - Hovering shows a vertical line and a tooltip like "Q3 7:42 · LAL 78 – 71 BOS".
    - It redraws on resize, on property changes and on `ActualThemeChanged`. An empty flow draws nothing.
  - **`Sparkline` control:** dependency properties `Points` (IReadOnlyList<(double X, double Margin)>?), `HomeTeamId`, `AwayTeamId`, `Season`. It is a small filled margin shape, about 80×24, with no axes. Null points draw a faint flat line as a placeholder.

- [ ] **Step 1: Write the failing tests:**
  - `Steps_hold_margin_until_next_score`
  - `Scale_rounds_up_to_multiple_of_five`
  - `Overtime_widens_the_game_and_adds_marks` *(Review Focus 1)*
  - `Nearest_point_at_or_before_pointer`
- [ ] **Step 2:** Run `--filter FlowLayoutTests`. Expected: FAIL.
- [ ] **Step 3: Implement** `FlowLayout`, then the controls, using theme resources for lines and text.
- [ ] **Step 4:** Run the tests, then build the app. Expected: PASS, 0 warnings.
- [ ] **Step 5:** Commit: `"Game flow chart and sparkline controls"`.

### Task 9: Game and Games pages, and links

**Files:**
- Create: `src/Pivot.App/Views/GamePage.xaml(.cs)`, `src/Pivot.App/Views/GamesPage.xaml(.cs)`.
- Modify:
  - `src/Pivot.App/Navigator.cs` (add tag "Game", which takes a string game id, and map "Games" to `GamesPage`)
  - `src/Pivot.App/AppServices.cs` (register `GameDetailsService` as a singleton and the two view models as transient)
  - `ComparePage` (head-to-head game rows link to the game)
  - `PlayerPage` (game log rows link to the game)
- Consumes: Tasks 5–8, `Navigator`, and `CompareViewModel.AddPlayer` (Plan 2).

- [ ] **Step 1: Game page.**
  - Header: away abbreviation, name and score, "–", then the same for home. Below it, the SubText and the line score table, with one column per period and a total.
  - Graph card: `GameFlowChart` at 280 px high. The summary line reads "Largest lead LAL 14 · BOS 9 · 7 lead changes · 4 times tied". The run labels follow.
    - While loading, a `ProgressRing` with "Loading game flow…" is shown.
    - The FlowMessage shows in an informational `InfoBar`.
  - Box score, one card per team (away first):
    - "Starters" and "Bench" headings, or a single list with the note "Starters not loaded" when they aren't known.
    - Columns: Player, Pos, MIN, PTS, REB, AST, STL, BLK, TOV, PF, FG, 3P, FT, +/−. Numbers use tabular figures, and a totals row ends the list.
    - Clicking a player name opens the Player page. A small "+" button adds the player to Compare (`AddPlayer`, then stay on the page and show a short "Added to Compare" note; if Compare is full, say "Compare already has 4 players").
  - Not found: "Game not found" centred.
- [ ] **Step 2: Games page.**
  - Top bar: `CalendarDatePicker` bound to `Date`, plus "‹" and "›" buttons for `Previous` and `Next`, disabled at the ends.
  - A list of games for the day: away abbreviation and score, "@", home abbreviation and score, the status, and a `Sparkline`. Clicking a game opens the Game page.
  - The message appears when there are no games.
- [ ] **Step 3: Links.**
  - Compare's head-to-head games list and the Player page's game log rows are clickable and go to `Navigator.Go("Game", gameId)`.
  - Add `GameId` to Plan 2's `GameLogRow` and `H2HGame` displays if they don't carry it already (`H2HGame` has it; `GameLogRow` needs it added, with its test updated).
- [ ] **Step 4:** Run the full suite and build the app. Expected: PASS, 0 warnings.
- [ ] **Step 5: F5 checklist for the human:**
  - Games opens on the latest game day; step back and forward.
  - Open a recent game: the graph loads within a few seconds, with runs and summary, and both teams' colours are readable in light and dark.
  - Open an overtime game: the OT marker and line score show.
  - Open a 1997 game: either the flow loads or the "isn't available" message shows; the box score shows either way.
  - Go offline and open a game you haven't opened before: the box score shows with the connection message.
  - Reopen a game: it loads instantly.
  - From the Player game log and Compare head-to-head, click a game, and from the box score click a player.
- [ ] **Step 6:** Commit: `"Game and Games pages with links"`.

---

## Notes on choices

- **Box score from local data, not the box score endpoint.** The synced player lines already hold every number in a traditional box score. Only starters and positions need the network, which keeps the box score working offline and fast.
- **v3 with v2 fallback.**
  - NBA.com's v3 play-by-play and box score endpoints cover recent seasons, while the v2 ones have stopped returning data for the newest seasons.
  - Trying v3 first and falling back to v2 gives the widest coverage back to 1996-97.
  - Which one actually works for very old games can only be confirmed on the owner's machine.
- **No pre-fetching during sync** (spec §8 left this open). It keeps the nightly update light. The Games list shows sparklines for games already opened, and a faint flat line otherwise.
- **The scoring-run threshold is 10–0** (spec §8 left this open).
