# Game tabs, larger previews, wide layouts and game labels Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give special games a name, make every page fill a wide window, split the Game page into Overview and Box score, and replace the hover preview with a large panel.

**Architecture:** Rules and layout maths live in `Pivot.Core` and are unit-tested; `Pivot.App` holds controls and XAML. The "one size up" step is one scaling panel around the shell's page frame, so no page needs its own wide styles. The Cup final is stored under its own season type.

**Tech Stack:** C#/.NET 10, WinUI 3 (Windows App SDK 2.7.2), CommunityToolkit.Mvvm, Microsoft.Data.Sqlite, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-21-pivot-game-wide-layout-design.md`

## Checked while planning (2026-12-21, live NBA.com data)

- `scheduleleaguev2` carries Cup labels from 2023-24, the first Cup. 2022-23 has none.
- Labels read `gameLabel` "Emirates NBA Cup", `gameSubLabel` "East Group A", "West Quarterfinal", "East Semifinal" or "Championship".
- The final has a `006` game id. `leaguegamelog` returns it with `SeasonType=IST`, together with that season's regular Cup games, so only `006` rows may be kept.
- The final needs its own season type: `NBA Cup`.

## Global Constraints

- Debug and Release builds of `src/Pivot.App` (`-p:Platform=x64`): 0 warnings, 0 errors. All of `tests/Pivot.Core.Tests` passes.
- Never put a second `ContentPresenter` in the `Card` template.
- Rounds: "First Round", "Conference Semifinals", "Conference Finals", "NBA Finals". Label form: "First Round · Game 3", then "BOS leads 2–1", "Series tied 1–1" or "BOS wins 4–1" (en dash).
- Wins needed: 4, except 3 in the First Round up to and including 2001-02.
- Preview: 0.5 s delay, about 250 ms, about twice the card's width, never on touch, instant with Windows animations off.
- Step up at 1600 px of content width.
- The Cup final never counts in averages, records or splits.

## Review Focus

- A playoff series still being played, with unplayed games stored: numbered by date, no series score on an unplayed game.
- A past-season schedule fetch that fails: scores and earlier labels stay, and it is retried next time.
- A window narrower than one card: one card, no negative widths.
- A preview near a window edge, or in a window smaller than the panel: the panel stays inside the window.
- The page changes or the list scrolls while a preview is open: the preview closes.

---

### Task 1: Store labels and the Cup final

**Files:** create `Data/Migrations/006_game_labels.sql`; modify `Data/{Migrations,Records,PivotDb}.cs`, `Nba/Mappers.cs`, `Sync/SyncService.cs`, `Seasons.cs`; tests in `MigrationTests`, `ScheduleTests`, `SyncServiceTests`.

**Produces:**
- `SeasonTypes.Regular`, `.Playoffs`, `.Cup` ("NBA Cup")
- `GameSummary` and `ScheduledGame` gain `string? Label = null, string? SubLabel = null`
- `PivotDb.SetGameLabels(IEnumerable<ScheduledGame>)`: updates labels of stored games only
- `PivotDb.HasUnscoredCupFinal(string season, DateOnly onOrBefore)`

- [ ] Tests: migration to version 6 keeps rows; the mapper maps `006` to "NBA Cup" and reads both labels; `SetGameLabels` never inserts.
- [ ] Sync tests: a past Cup season stores only the `006` game from the `IST` log and labels its regular games; it is not fetched again once final; seasons before 2023-24 make neither call; the current season fetches the `IST` log only when a stored final has no score; a failed labels fetch keeps earlier labels.
- [ ] Implement, run all tests, commit.

### Task 2: Game labels

**Files:** create `Games/GameLabels.cs`; modify `GameRows.cs`, `GamesViewModel.cs` (`GameListItem`), `GameViewModel.cs`, `PivotDb.cs`; test `GameLabelTests.cs`.

**Produces:**
- `record GameLabel(string Title, string Detail)`; `GameLabels.For(PivotDb db, GameSummary g) -> GameLabel?`
- `GameLabels.Series(GameSummary g, IReadOnlyList<GameSummary> teamPlayoffGames) -> GameLabel`
- `PivotDb.GetTeamPlayoffGames(int teamId, string season)`, oldest first, played or not
- `GameListItem.Label`, `.LabelDetail`; `GameViewModel.LabelText`

- [ ] Tests: rounds and game numbers; leads, tied and wins; best of 5 in 2001-02 and best of 7 in 2002-03; an unplayed game has a number but no score; "NBA Cup · East Group A"; "NBA Cup · Championship"; "Christmas Day"; no label otherwise; the accessible name includes the label.
- [ ] Implement, run, commit. Check the labels read-only against the live database.

### Task 3: Fill wide windows

**Files:** create `Layout/ContentScale.cs`, `App/Controls/StepScale.cs`; modify `CardGridMath.cs`, `CardGridLayout.cs`, `PageColumn.cs`, the shell window, page XAML with fixed widths; tests `ContentScaleTests`, `CardGridMathTests`.

**Produces:**
- `ContentScale.For(double width) -> double`: 1 below 1600, 1.15 from 1600
- `CardGridMath.Fit(double available, int count, double min = 360, double spacing = 12) -> CardGrid`: rows are always filled; with fewer cards than columns, cards widen up to about twice the minimum

- [ ] Tests for both, then implement. `StepScale` measures its child at width/scale and draws it scaled.
- [ ] `PageColumn` has no limit by default; Settings keeps a 720 px reading width.
- [ ] Build, run, commit.

### Task 4: Bigger Home and cards

**Files:** `GameCard.xaml(.cs)`, `HomePage.xaml`.

- [ ] Card: 56 px logos, 36 px scores, 140 px minimum height, label line above the status. Standings rows: 28 px logos, 52 px high, body-size text.
- [ ] Build, commit.

### Task 5: Game page tabs

**Files:** create `Layout/StatRowMath.cs`, `App/Controls/{StatRowPanel,LineScoreTable}.cs`; modify `GameViewModel.cs`, `GamePage.xaml(.cs)`; tests `StatRowMathTests`, `GameViewModelTests`.

**Produces:**
- `record TopPlayer(int PlayerId, string Name, int TeamId, int Pts, int Reb, int Ast)`; `GameLeaders.Top(IEnumerable<BoxLine>, int teamId, int count)`, by points, then rebounds plus assists, then name; players without minutes are skipped
- `GameViewModel.TopPlayers`: away then home, three each
- `StatRowMath.Fit(double width, int cells) -> (double Name, double Cell)`
- `LineScoreTable.Show(...)`, reused by Task 6

- [ ] Tests, then implement. Tabs are a `SelectorBar`, hidden for an unplayed game. The chosen tab and "More stats" survive Back.
- [ ] Build, commit.

### Task 6: Large hover preview

**Files:** create `Games/GamePreviews.cs`, `Layout/PreviewPlacement.cs`, `App/Controls/GamePreviewPanel.xaml(.cs)`; rewrite `CardPreview.cs`; delete `CardGrowth.cs` and its tests; tests `GamePreviewTests`, `PreviewPlacementTests`.

**Produces:**
- `record GamePreview(GameFlow? Flow, FlowSummary? Summary, TopPlayer? Away, TopPlayer? Home)`; `GamePreviews.Load(PivotDb db, GameListItem g)`
- `PreviewPlacement.Fit(LayoutRect card, double panelHeight, double windowWidth, double windowHeight) -> LayoutRect`

- [ ] Tests: centred on the card; clamped at each edge; a small window; a preview with and without a stored flow.
- [ ] Implement with a `Popup` and an animated clip that starts at the card's rectangle. Leaving, wheel, page unload and losing focus close it.
- [ ] Build, commit.

### Task 7: Verify

- [ ] All tests; Debug and Release builds; launch; no crash events; check at 1280, 1920 and 2560 px where the screen allows; review the whole branch; update the roadmap.
