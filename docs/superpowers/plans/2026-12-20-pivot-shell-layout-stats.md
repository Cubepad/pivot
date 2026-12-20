# Pivot Plan 5: Shell, Layout and Stats Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the app nicer to use every day:
- sync on demand, with a "Last updated" time and a startup toggle;
- back and forward navigation that restores each page;
- one consistent page layout that uses wide windows with two columns;
- each player in Compare picks their own season;
- a new rTS% stat.

**Architecture:**
- **Logic in Core:** everything that can be pure lives in Pivot.Core with xUnit tests. That covers navigation history, the last-updated wording, column maths, rTS% and Compare's per-player seasons.
- **App side:** the shell gains back and forward buttons and a Refresh button, plus a Settings page.
- **Layout controls:**
  - `PageColumn` gives every page the same width and anchoring.
  - `ResponsiveColumns` switches between one and two columns from its own width.
- **Data:**
  - League true shooting is computed from `team_game_lines`.
  - Saved comparisons gain per-player seasons through migration 004.

**Tech Stack:** C#/.NET 10, WinUI 3 (Windows App SDK 2.7.2, packaged), CommunityToolkit.Mvvm 8.4.2, Microsoft.Data.Sqlite, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-17-pivot-design.md`, specifically §6 and the roadmap notes "More for Plan 5 (added 2026-12-20)". Home, global search, logos, headshots and team colour washes move to Plan 6 (see Notes on choices).

## Global Constraints

- **Build and tests:**
  - Tests run with `dotnet test tests/Pivot.Core.Tests`.
  - The app builds with `dotnet build src/Pivot.App -p:Platform=x64`, which must end with **0 warnings, 0 errors** after every task.
  - dotnet is `"C:\Program Files\dotnet\dotnet.exe"`, with `DOTNET_CLI_TELEMETRY_OPTOUT=1`.
- **Threading:**
  - Season-sized reads never run on the UI thread.
  - A `PivotDb` is never shared across threads; each operation opens its own through `Func<PivotDb>`.
  - VM state changes only through `dispatch`, and a newer load makes older results be ignored.
- **Settings keys** live in the existing `settings` table:
  - `sync.on_startup`: `"true"` or `"false"`. Missing means true.
  - `sync.last_updated`: an ISO 8601 UTC round-trip string (`"O"` format).
- **Last updated wording**, from the local date of the last clean sync:
  - Same day: `"Last updated {time}"`, with time in the culture's short time pattern (`"t"`).
  - Previous day: `"Last updated yesterday"`.
  - Same year: `"Last updated {d MMM}"`.
  - Older: `"Last updated {d MMM yyyy}"`.
  - No sync recorded: `"Not synced yet"`.
- **Navigation history:**
  - At most **50** entries; the oldest are dropped.
  - A no-op navigation (same page and parameter) adds no entry.
  - Back: the title bar button (tooltip `"Back (Alt+Left)"`), Alt+Left, and mouse button 4 (XButton1).
  - Forward: the title bar button (tooltip `"Forward (Alt+Right)"`), Alt+Right, and mouse button 5 (XButton2).
  - Buttons are disabled when there is nowhere to go.
- **Page layout:**
  - Every page's content sits in one `PageColumn`, anchored **left**.
  - Page padding is 32 left/right and 24 top. The content column is at most **1400** wide.
  - No page centres its main content, so nothing jumps sideways when the window is resized or maximised.
- **Two columns:**
  - `ResponsiveColumns` shows two columns when its own available width is **≥ 1100** effective pixels, otherwise one column with the first child on top.
  - Spacing is 24 between columns and 16 between stacked rows.
- **rTS%:**
  - rTS% = player TS% − league TS% for the same season and season type.
  - League TS% = Σpts ÷ (2 × (Σfga + 0.44 × Σfta)) over all `team_game_lines` of that season and type.
  - Over rows from several seasons, the league figure is weighted by the player's true-shooting attempts (FGA + 0.44 × FTA) in each row.
  - Shown ×100 with one decimal and a sign: `"+4.2"`, `"−1.3"` (U+2212 minus), `"0.0"`.
  - Higher is better.
  - It is null, shown as "—", when the player has no true-shooting attempts or any counted row has no league figure.
- **Compare seasons:**
  - Each Compare player has their own season.
  - A newly added player starts on the newest season in which they have a Regular Season game with minutes > 0, or the current season if none.
  - Each player's picker lists only seasons in which they have Regular Season games, newest first.
  - Saved comparisons store each player's season.
  - The Compare add-player box is at most **420** wide (was 280).

## Review Focus

1. **Rapid back/forward while pages are still loading:** the history index stays consistent, the newest page wins, nothing crashes, and the nav selection matches the page shown. *Task 1 tests back/forward/push sequences; Task 2 checks re-entrancy by reading.*
2. **A refresh pressed while the startup sync is running:** never two syncs at once. The button is disabled while syncing. A run that ends with an error or is cancelled does not move "Last updated". *Task 3 tests.*
3. **Resizing across the 1100 breakpoint on a loaded page:** content reflows without losing its tab, season or scroll, and there is no layout loop. Unbounded width (inside a horizontal ScrollViewer) gives one column. *Task 5 tests the column maths; Task 6 reviews each page.*
4. **rTS% with missing inputs:** a season without team lines, or a player with 0 FGA and 0 FTA, gives "—", never 0 or NaN. *Task 7 tests.*
5. **A Compare player with no Regular Season games at all** (for example only playoff games, or a rookie before debut): their season is the current season, their rows are "—", and the page message stays sensible. Old saved comparisons with no stored seasons open on each player's default season. *Task 8 tests.*

---

### Task 1: Navigation history (Core)

**Files:**
- Create: `src/Pivot.Core/Navigation/NavHistory.cs`
- Test: `tests/Pivot.Core.Tests/NavHistoryTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record NavEntry(string Tag, object? Parameter, object? State);`
  - `public sealed class NavHistory`, with members:
    - `public const int Capacity = 50;`
    - `NavEntry? Current`, `bool CanGoBack`, `bool CanGoForward`
    - `void Push(string tag, object? parameter)`
    - `void SaveState(object? state)`
    - `NavEntry? Back()`, `NavEntry? Forward()`
- Behaviour:
  - `Push` drops every forward entry, appends `new NavEntry(tag, parameter, null)` and makes it current. It drops the oldest entry once the count exceeds `Capacity`.
  - `SaveState` replaces `Current` with `Current with { State = state }`, and does nothing when there is no current entry.
  - `Back` and `Forward` move the index and return the new current entry, or return null and leave everything unchanged when they can't move.
  - `Push` of an entry equal in tag and `Equals(parameter)` to `Current` does nothing.

- [ ] **Step 1: Write the failing tests** in `NavHistoryTests`:
  - `Push_back_forward_walk_the_list`: push A, B, C. `Back()` gives B and `Back()` gives A. Then `CanGoBack` is false, `Back()` is null and `Current` is still A. `Forward()` gives B.
  - `Push_after_back_drops_forward_entries`: push A, B, C, `Back()`, push D. Now `CanGoForward` is false, and `Back()` gives B.
  - `Same_tag_and_parameter_is_not_pushed`: push ("Team", `new TeamRef(5, "2025-26")`) twice. `CanGoBack` is false. Record parameters compare by value.
  - `State_is_kept_per_entry`: push A, `SaveState("s1")`, push B, `Back()`. `Current.State` is "s1". `Forward()` gives `State` null.
  - `Capacity_drops_the_oldest`: push 51 distinct entries (`"P"`, i). Stepping back 49 times reaches entry 1 (entry 0 is gone) and `CanGoBack` is false.
- [ ] **Step 2: Run** `dotnet test tests/Pivot.Core.Tests --filter NavHistoryTests`. Expected: FAIL (type not found).
- [ ] **Step 3: Implement `NavHistory`** as a list plus an index.
- [ ] **Step 4: Run the filtered tests, then the full suite.** Expected: PASS.
- [ ] **Step 5: Commit** "Navigation history".

### Task 2: Back and forward in the shell (App)

**Files:**
- Modify: `src/Pivot.App/Navigator.cs`, `src/Pivot.App/MainWindow.xaml(.cs)`
- Create: `src/Pivot.App/IPageState.cs`
- Modify the pages that have state the user changes: `TeamPage`, `PlayerPage`, `StandingsPage`, `GamesPage`. Check `TeamsPage`, `GamePage`, `TeamComparePage`, `ComparePage` and `SavedPage`, and add state only where the user can change something on the page that isn't already in the parameter. ComparePage's VM is a singleton, so it needs none.

**Interfaces:**
- Consumes: `NavHistory` and `NavEntry` from Task 1.
- Produces:
  - `public interface IPageState { object? SaveState(); void RestoreState(object state); }`
  - `Navigator` gains:
    - `bool CanGoBack` and `bool CanGoForward`, plus `event EventHandler? HistoryChanged`;
    - `void GoBack()` and `void GoForward()`.
  - `Navigator.Go(tag, parameter)` keeps its current signature and behaviour for callers.

- [ ] **Step 1: Navigator.**
  - Before every navigation away, if the current Frame content is `IPageState`, store `SaveState()` with `_history.SaveState`.
  - `Go` and nav-item clicks call `_history.Push` only when they actually navigate; keep the existing same-page guard.
  - `GoBack` and `GoForward` take the entry, navigate the Frame to its page with `entry.Parameter` using `SuppressNavigationTransitionInfo`, and update the NavigationView selection with the existing `Select(tag)`. When `entry.State` is not null and the new page is `IPageState`, they then call `RestoreState(entry.State)`.
  - After every navigation, call `_frame.BackStack.Clear()`, because the history list is the only history. Then raise `HistoryChanged`.
  - A GoBack or GoForward arriving while the previous one is still inside `Frame.Navigate` is ignored. Use a `_navigating` flag.
- [ ] **Step 2: Shell UI.**
  - In `MainWindow.xaml`, put Back and Forward buttons in `TitleBar.LeftHeader`. Use Segoe Fluent icons `&#xE72B;` and `&#xE72A;`, the tooltips from Global Constraints, and `AutomationProperties.Name` set to "Back" and "Forward".
  - Bind `IsEnabled` from `HistoryChanged`.
  - Add `KeyboardAccelerator`s on the root Grid: Modifiers `Menu` with Key `Left` and Key `Right`.
  - Add a `PointerPressed` handler on the root, registered with `AddHandler(..., handledEventsToo: true)`. It reads `e.GetCurrentPoint(root).Properties.IsXButton1Pressed` and `IsXButton2Pressed`.
  - Keep `IsBackButtonVisible="Collapsed"` on the NavigationView.
- [ ] **Step 3: Page state.** Each page's state is a small private record, restored by re-running its normal load or selection path:
  - `TeamPage`: `(Season, Tab)`. If the restored season differs from the loaded one, call `Load(new TeamRef(id, season))`; set the SelectorBar tab directly.
  - `PlayerPage`: the game-log season, and any tab or section selection it has.
  - `StandingsPage`: the selected season, plus the sort column and direction if the page keeps them.
  - `GamesPage`: the selected day.
  - `RestoreState` must cope with values that no longer exist. If a season is gone, keep the page's default.
- [ ] **Step 4: Build.** The app build has 0 warnings. The full test suite passes.
- [ ] **Step 5: Commit** "Back and forward navigation".
- F5 check, for the report:
  - Standings, then pick 2005-06, then click a team, then the Splits tab, then a game. Going Back reaches the Team page on Splits for 2005-06, and Back again reaches Standings on 2005-06.
  - Forward retraces the same steps.
  - Alt+Left and Alt+Right and the mouse side buttons do the same.

### Task 3: Sync control (Core)

**Files:**
- Create: `src/Pivot.Core/Sync/SyncText.cs`
- Modify: `src/Pivot.Core/ViewModels/ShellViewModel.cs`
- Test: `tests/Pivot.Core.Tests/SyncTextTests.cs`, `tests/Pivot.Core.Tests/ShellViewModelTests.cs`

**Interfaces:**
- Produces:
  - `public static string SyncText.LastUpdated(DateTimeOffset? last, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture)`.
  - The `ShellViewModel` constructor becomes `(Func<IProgress<SyncProgress>, CancellationToken, Task> runSync, Action<Action>? dispatch = null, Func<PivotDb>? openDb = null, TimeProvider? time = null)`. It reads both settings in the constructor; a database failure is ignored and the defaults apply.
  - New `ShellViewModel` members:
    - `[ObservableProperty] DateTimeOffset? LastUpdated`
    - `string LastUpdatedText` (raises change with `LastUpdated`)
    - `[ObservableProperty] bool SyncOnStartup` (setting it persists `sync.on_startup`)
    - `bool CanRefresh` (equals `!IsSyncing`, and raises change with it)
- Behaviour:
  - `StartSyncAsync` sets `LastSyncError = null` at the start of each run.
  - On a run that ends with no exception, no cancellation and `LastSyncError == null`, it sets `LastUpdated = time.GetUtcNow()` and saves `sync.last_updated`.
  - A second call while syncing returns at once, as today.

- [ ] **Step 1: Write the failing tests.**
  - `SyncTextTests`, using `CultureInfo.InvariantCulture` and `TimeZoneInfo.Utc`, with now = 2026-12-20 15:00Z:
    - Last = 2026-12-20 09:41Z gives `"Last updated 09:41"`.
    - Last = 2026-12-19 23:59Z gives `"Last updated yesterday"`.
    - Last = 2026-11-03 gives `"Last updated 3 Nov"`.
    - Last = 2025-12-30 gives `"Last updated 30 Dec 2025"`.
    - Null gives `"Not synced yet"`.
    - A zone test: last = 2026-12-20 03:00Z with zone UTC−5 is the previous local day, so it gives `"Last updated yesterday"`.
  - `ShellViewModelTests`, with a temp DB, an inline dispatch and a `FakeTimeProvider` (or a small fake):
    - `Successful_run_sets_last_updated_and_persists_it`: a new VM over the same DB reads it back.
    - `Run_with_progress_error_does_not_move_last_updated`.
    - `Throwing_run_does_not_move_last_updated`.
    - `Cancelled_run_does_not_move_last_updated`.
    - `Second_start_while_syncing_is_ignored`: the run delegate is called once, using a TaskCompletionSource gate.
    - `Error_is_cleared_when_a_new_run_starts`.
    - `Sync_on_startup_defaults_true_and_persists_false`.
    - `CanRefresh_follows_IsSyncing`.
- [ ] **Step 2: Run** the filtered tests. Expected: FAIL.
- [ ] **Step 3: Implement.** Keep `FinalText()` as it is. The existing ShellViewModel tests must still pass unchanged.
- [ ] **Step 4: Run** the full suite. Expected: PASS.
- [ ] **Step 5: Commit** "Sync control in the shell view model".

### Task 4: Refresh button and Settings page (App)

**Files:**
- Modify: `src/Pivot.App/MainWindow.xaml(.cs)`, `src/Pivot.App/App.xaml.cs`, `src/Pivot.App/AppServices.cs`, `src/Pivot.App/Navigator.cs`
- Create: `src/Pivot.App/Views/SettingsPage.xaml(.cs)`

**Interfaces:**
- Consumes: `ShellViewModel.LastUpdatedText`, `SyncOnStartup`, `CanRefresh` and `StartSyncAsync` from Task 3.
- Produces: the Navigator tag `"Settings"` goes to `SettingsPage`.

- [ ] **Step 1: Shell footer.**
  - The pane footer shows the existing ring and status on one line, then `LastUpdatedText` in caption style.
  - Next to them is a Refresh button: icon `&#xE72C;`, tooltip "Refresh now", `AutomationProperties.Name` "Refresh now", `IsEnabled` bound to `CanRefresh`. It calls `_ = ViewModel.StartSyncAsync()`.
  - `LastUpdatedText` is re-evaluated every minute with a `DispatcherQueueTimer` on the window, so "yesterday" becomes correct after midnight. Stop the timer when the window closes.
- [ ] **Step 2: Settings.**
  - Set `IsSettingsVisible="True"` on the NavigationView, and map its settings item to tag "Settings".
  - `SettingsPage` has one `ToggleSwitch`, "Sync on startup", bound two-way to `ShellViewModel.SyncOnStartup`. Under it is the caption "When off, Pivot only syncs when you press Refresh."
  - The page uses the same root padding as the other pages (32,24,32,0). Task 5 later moves it into `PageColumn` along with every other page.
- [ ] **Step 3: Startup.**
  - `AppServices` passes `openDb` and `TimeProvider.System` to `ShellViewModel`.
  - `App.OnLaunched` starts the sync only when the database migrated and `shell.SyncOnStartup` is true.
  - When startup sync is off, the status text reads "Up to date" only after a run. Before any run this session it shows nothing: set `SyncStatusText = ""` and hide the ring.
- [ ] **Step 4: Build.** 0 warnings. Full suite passes.
- [ ] **Step 5: Commit** "Refresh button, last updated and Settings".
- F5 check, for the report:
  - Turn "Sync on startup" off and restart: no sync runs, and "Last updated …" shows.
  - Press Refresh: the ring spins, the button is disabled, and afterwards "Last updated {now}" shows.

### Task 5: Consistent page layout and responsive columns

**Files:**
- Create: `src/Pivot.Core/Layout/ColumnLayout.cs`, `tests/Pivot.Core.Tests/ColumnLayoutTests.cs`
- Create: `src/Pivot.App/Controls/PageColumn.cs`, `src/Pivot.App/Controls/ResponsiveColumns.cs`
- Modify: `src/Pivot.App/App.xaml` (resources), and every page in `src/Pivot.App/Views/*.xaml`

**Interfaces:**
- Produces:
  - `public readonly record struct ColumnSplit(bool TwoColumns, double LeftWidth, double RightWidth);`
  - `public static ColumnSplit ColumnLayout.Split(double available, double breakpoint, double leftFraction, double spacing)`:
    - When `available` is finite and ≥ `breakpoint`: `LeftWidth = (available − spacing) × leftFraction` and `RightWidth = available − spacing − LeftWidth`.
    - Otherwise, one column with both widths = `available`, which can be infinite.
    - `leftFraction` is clamped to [0.2, 0.8].
  - `PageColumn : Panel`, with dependency property `MaxContentWidth` (default 1400). It measures and arranges its single child at width `min(available, MaxContentWidth)`, at x = 0, and passes height through.
  - `ResponsiveColumns : Panel`, with dependency properties `Breakpoint` (1100), `LeftFraction` (0.5), `ColumnSpacing` (24) and `RowSpacing` (16).
    - It uses exactly the first two children; more children are a programming error, so throw in debug.
    - In two-column mode it arranges them side by side, top-aligned, with height = the taller child.
    - In one-column mode it stacks them.
    - It uses `ColumnLayout.Split`.
    - Collapsed children take no space, and a lone visible child gets the full width.
- Resources in `App.xaml`: `PagePadding` = `32,24,32,0`.

- [ ] **Step 1: Write the failing tests** in `ColumnLayoutTests`:
  - `Split(1400, 1100, 0.4, 24)` gives two columns, with left 550.4 and right 825.6 (within 1e-9).
  - `Split(1100, 1100, 0.5, 24)` gives two columns, each 538.
  - `Split(1099.9, 1100, 0.5, 24)` gives one column, with width 1099.9.
  - `Split(double.PositiveInfinity, 1100, 0.5, 24)` gives one column.
  - `Split(1400, 1100, 0.95, 24)` gives left = 1376 × 0.8.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement `ColumnLayout`.** **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: App controls.** Implement `PageColumn` and `ResponsiveColumns`. Changing a property calls `InvalidateMeasure`. Never call `InvalidateMeasure` from inside a measure or arrange pass.
- [ ] **Step 6: Apply to every page:** Compare, Game, Games, Player, Saved, Standings, Team, TeamCompare, Teams, Placeholder, and Settings if it exists.
  - Each page root keeps its padding from `PagePadding` and its existing ScrollViewer (keep the `Margin="-32,0" Padding="32,0"` scrollbar trick).
  - Each page puts all its content inside one `PageColumn`.
  - Remove every `MaxWidth="1040"` and every centring of the main content. Empty and not-found messages may stay centred inside the column.
  - Standings and the Games list now also sit in the 1400 column instead of stretching to the window.
- [ ] **Step 7: Build.** 0 warnings. Full suite passes.
- [ ] **Step 8: Commit** "One page layout everywhere, responsive columns".
- F5 check, for the report: on a maximised window, every page's content starts at the same x position, 32 px from the pane. Resizing never moves the left edge.

### Task 6: Two-column page layouts

**Files:**
- Modify: `src/Pivot.App/Views/GamePage.xaml(.cs)`, `PlayerPage.xaml(.cs)`, `TeamPage.xaml(.cs)`, `TeamComparePage.xaml(.cs)`, `ComparePage.xaml(.cs)`

**Interfaces:**
- Consumes: `ResponsiveColumns` and `PageColumn` from Task 5. No Core changes.

Each page keeps its header full width, then uses one `ResponsiveColumns` as follows:

| Page | Left (first child) | Right (second child) | LeftFraction |
|---|---|---|---|
| Game | Line score, game-flow graph, summary (largest lead, lead changes, ties, runs) | Both box scores | 0.42 |
| Player | Bio details and current-season tiles | Career table, then game log | 0.36 |
| Team, Overview tab only | Record card, then the win % trend chart | Stats table | 0.5 |
| Team compare | Stat rows | Trend chart, then head-to-head | 0.5 |
| Compare, all three modes | Stat rows | That mode's chart, plus the game list in head-to-head mode | 0.55 |

- [ ] **Step 1: Restructure each page's XAML** as in the table. Element names and code-behind references stay the same wherever possible; move elements, don't rebuild them.
  - Box scores already scroll sideways inside their own ScrollViewer, and they keep that in the right column.
  - The Team page's other tabs (Schedule & results, Splits, Roster) stay one column.
- [ ] **Step 2: Check, by reading each page:**
  - Visibility toggles still target the moved elements.
  - The empty, loading and error states still cover the content area.
  - Nothing sets a fixed width that would force a horizontal scroll at 1100–1400.
- [ ] **Step 3: Build.** 0 warnings. Full suite passes.
- [ ] **Step 4: Commit** "Two-column layouts on wide windows".
- F5 check, for the report:
  - At about 1600 px, the Game page shows the graph beside the box score.
  - Narrowing the window below about 1400 px (pane open) stacks the columns without losing the selected tab or scroll position.
  - The Player, Team Overview, Team compare and Compare pages each split as in the table.

### Task 7: rTS% (Core, plus Compare and Player display)

**Files:**
- Create: `src/Pivot.Core/Stats/LeagueAverages.cs`, `tests/Pivot.Core.Tests/RelativeShootingTests.cs`
- Modify:
  - `src/Pivot.Core/Data/PivotDb.cs` (`GetLeagueAverages`)
  - `src/Pivot.Core/Compare/Comparisons.cs`
  - `src/Pivot.Core/Stats/StatTotals.cs` (`StatKeys.Advanced`)
  - `src/Pivot.Core/Stats/StatFormat.cs`
  - `src/Pivot.Core/ViewModels/CompareViewModel.cs`
  - `src/Pivot.Core/ViewModels/PlayerViewModel.cs`
  - `src/Pivot.App/Views/CompareRows.cs`
  - `src/Pivot.App/Views/PlayerPage.xaml(.cs)`
- Test: `tests/Pivot.Core.Tests/PlayerQueryTests.cs` (the query), `ComparisonsTests.cs`, `StatFormatTests.cs`, `PlayerViewModelTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record LeagueAverages(IReadOnlyDictionary<(string Season, string SeasonType), double> TsPct)`, with:
    - `public static LeagueAverages Empty`
    - `public double? Ts(string season, string seasonType)`
    - `public double? RelativeTs(IEnumerable<PlayerGameRow> rows)`. This is the player's TS% over the rows, minus Σ(tsa × leagueTs) ÷ Σtsa over rows with tsa > 0, where tsa = FGA + 0.44 × FTA. It returns null when Σtsa = 0 or any row with tsa > 0 has no league figure.
  - `PivotDb.LeagueAverages GetLeagueAverages()`: one grouped query, `games` joined to `team_game_lines`, grouped by season and season_type. Seasons where Σ(fga + 0.44 × fta) = 0 are left out.
  - `StatKeys.Advanced` becomes `["TS%", "rTS%", "EFG%", "USG%", "AST/TO"]`.
  - `StatFormat`:
    - The label for "rTS%" is "rTS%".
    - `Format("rTS%", v, any view)` gives a signed ×100 value to one decimal, using U+2212 for the minus sign. A value that rounds to zero shows as "0.0".
  - `Comparisons.ThisSeason`, `HeadToHead` and `Career` each gain a final `LeagueAverages league` parameter. `RowValue` computes "rTS%" from the rows behind each total, so `BuildRows` needs the rows: pass the row lists alongside the totals.
  - `CompareViewModel` reads `GetLeagueAverages()` with the players' games, cached in the same way and cleared on `Refresh`.
  - `PlayerViewModel` loads it as part of its existing background load.
  - `CareerSeasonRow` gains `double? RtsPct`, after `TsPct`.
  - `PlayerViewModel` gains `double? CurrentRts`.

- [ ] **Step 1: Write the failing tests.**
  - `RelativeShootingTests`:
    - One season with league TS 0.560 and a player with 20 pts, 15 FGA and 2 FTA: TS = 20 ÷ (2 × 15.88) = 0.62972. rTS = 0.06972, which formats as `"+7.0"`.
    - Two seasons, league 0.50 and 0.60. Rows with tsa 10 and 30 give a weighted league figure of 0.575.
    - 0 FGA and 0 FTA give null, which formats as "—".
    - A missing league season gives null.
    - Rows with tsa = 0 in an unknown season are ignored.
    - −0.00004 formats as "0.0".
    - −0.0126 formats as `"−1.3"`.
  - Query test, in `PlayerQueryTests`: two seasons of team lines give the exact expected `TsPct` values, and the Regular Season and Playoffs figures stay separate.
  - `ComparisonsTests`: the rTS% row has the expected values, with the leader being the higher value.
  - `PlayerViewModelTests`: career rows carry `RtsPct`, and `CurrentRts` is set.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement.** Update every existing caller and test of `Comparisons` to pass `LeagueAverages.Empty` or real values. **Step 4: Run** the full suite. Expected: PASS.
- [ ] **Step 5: Display.**
  - `CompareRows.cs`: put rTS% after TS% in the Advanced group.
  - Player page: add an rTS% tile beside TS%, and an rTS% column after TS% in the career table. Both use `StatFormat.Format("rTS%", …)`, and both appear in the rows' screen-reader names.
- [ ] **Step 6: Build.** 0 warnings.
- [ ] **Step 7: Commit** "rTS% on the player page and in Compare".

### Task 8: Each Compare player picks their own season

**Files:**
- Create: `src/Pivot.Core/Data/Migrations/004_compare_seasons.sql`. Register it as `(4, "004_compare_seasons.sql")` in `Migrations.All`, as an embedded resource like 002 and 003.
- Modify:
  - `src/Pivot.Core/ViewModels/CompareViewModel.cs`
  - `src/Pivot.Core/Compare/Comparisons.cs`
  - `src/Pivot.Core/Data/PivotDb.cs`, `Records.cs` (`SavedComparison`)
  - `src/Pivot.Core/ViewModels/SavedViewModel.cs`, if it shows seasons
  - `src/Pivot.App/Views/ComparePage.xaml(.cs)`
- Test: `CompareViewModelTests.cs`, `ComparisonsTests.cs`, `MigrationTests.cs`, `PivotDbTests.cs` or `LocalStoreTests.cs` (wherever saved comparisons are tested), `SavedViewModelTests.cs`

**Interfaces:**
- Produces:
  - `004_compare_seasons.sql`: `ALTER TABLE saved_comparisons ADD COLUMN player_seasons TEXT;`
  - `public record PlayerChip(int PlayerId, string Name, string Years, string Season, IReadOnlyList<string> Seasons);`. `Seasons` lists the player's Regular Season seasons, newest first, and is empty when they have none.
  - `CompareViewModel`:
    - `void SetPlayerSeason(int playerId, string season)` replaces the chip in place (a collection Replace) and recalculates. A season not in that chip's `Seasons` is ignored.
    - The shared `Season` and `Seasons` properties are removed.
  - `Comparisons.ThisSeason(IReadOnlyList<ComparedPlayer> players, IReadOnlyList<string> seasons, StatView view, string trendStat, LeagueAverages league)`. `seasons` is aligned with `players`, and each player's totals and last-10 games use their own season.
  - `SavedComparison` gains `IReadOnlyList<string?> Seasons`, aligned with `PlayerIds`; a null entry means "use the default".
  - `PivotDb.SaveComparison(string name, IReadOnlyList<int> playerIds, IReadOnlyList<string> seasons, string mode, DateTimeOffset createdAt)` stores the seasons comma-separated in `player_seasons`.
  - `GetSavedComparisons` returns a null season for a missing column value or a missing position.
  - `CompareViewModel.Load(saved)` uses the stored season when it is in the player's `Seasons`, otherwise the default from Global Constraints.
  - Message when every player has 0 games in their season: `"No games for these players in the chosen seasons"`.

- [ ] **Step 1: Write the failing tests.**
  - `Added_player_defaults_to_their_latest_regular_season`: a player whose last Regular Season was 2015-16 gets Season "2015-16", and their `Seasons` list is newest first.
  - `Player_with_no_regular_season_games_gets_current_season`.
  - `Players_compare_different_seasons`: a 2005-06 player against a 2015-16 player. The PTS row shows each player's own per-game value, and each player's LastTen comes from their own season.
  - `SetPlayerSeason_recalculates_and_ignores_unknown_seasons`.
  - `Save_and_load_keep_each_players_season`.
  - `Old_saved_comparison_without_seasons_uses_defaults`: a row inserted with `player_seasons` NULL.
  - Migration test: version 4 adds the column, and existing rows survive.
  - The all-empty message test.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement.** Update existing tests that used the shared `Season`. **Step 4: Run** the full suite. Expected: PASS.
- [ ] **Step 5: Compare page.**
  - Each player chip gets a compact season `ComboBox` (MinWidth 104), visible only in "This season" mode, with items from `chip.Seasons`.
  - Selecting a season calls `SetPlayerSeason`. Guard against the echo when the chip is replaced.
  - The ComboBox's `AutomationProperties.Name` is `"{Name} season"`.
  - Remove the shared season picker.
  - Set the add-player `AutoSuggestBox` MaxWidth to 420, and show each suggestion's years as the shell search does.
- [ ] **Step 6: Build.** 0 warnings.
- [ ] **Step 7: Commit** "Per-player seasons in Compare".
- F5 check, for the report:
  - Add Kobe Bryant and Stephen Curry, then set Kobe to 2005-06 and Curry to 2015-16. Points show about 35.4 and 30.1.
  - Save the comparison, reopen it from Saved, and both seasons are kept.

## Notes on choices

- **Plan 5 split in two.** The 2026-12-20 additions plus the existing Plan 5 row add up to about a dozen features. This plan takes the parts that change how every page works: sync control, navigation, layout, Compare seasons and rTS%. **Plan 6** takes Home, global search for teams and games, team logos and player headshots (logos first), the team colour washes, and the remaining visual polish. The washes and logos sit on top of the final page layouts, so they come after this plan.
- **Anchored left, not centred.** The spec allows either. Left matches Windows Settings and the Fluent guidance, and it keeps the content edge still while the window resizes. It's a single control (`PageColumn`), so switching to centred later is a small change.
- **Breakpoint on the content's own width**, not the window's. The navigation pane can be open or closed, so window-width triggers would split at the wrong times.
- **League TS% from team game lines.** Team totals equal the sum of the player lines, and the team table has about a tenth of the rows, so one grouped query is enough with no cache table.
- **rTS% is not in "league stat lists" yet.** No league-wide stat list exists in the app so far. When one is added, it takes rTS% from `LeagueAverages`.
- **Season pickers only in "This season" mode.** Head-to-head and Career don't use a season.
- **"Last updated" moves only on a clean run**, so it always means "everything was fetched as of then". Partial errors still show in the sync status.
