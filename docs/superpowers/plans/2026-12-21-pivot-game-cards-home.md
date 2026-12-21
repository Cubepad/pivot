# Game cards, Home and favourites (Plan 8) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the thin game rows on Home and Games with big team-coloured game cards that preview the game flow on hover, add favourite teams (pinned on Home with their standings), and restyle the Game page header and box scores.

**Architecture:**
- **Core** holds all the rules, unit-tested:
  - favourites storage;
  - the richer game item and its accessible name;
  - on-demand flow fetching;
  - Home's "Your teams" selection, ordering, de-duplication and standings;
  - the hover-growth anchor maths;
  - the box score band colour.
- **App** adds:
  - a `GameCard` control built on Plan 7's `Card`, `CardGridLayout` and `TeamSurfaceLayer`;
  - a hover/focus preview behaviour;
  - the rebuilt Home, Games and Game page layouts;
  - star buttons on the Team page and the Teams cards.

**Tech Stack:** C#/.NET 10, WinUI 3 (Windows App SDK 2.7.2), CommunityToolkit.Mvvm 8.4.2, Microsoft.Data.Sqlite, xUnit.

**Spec:**
- `docs/superpowers/specs/2026-12-21-pivot-ui-redesign-design.md`, section "Plan 8" and "Calls made before planning".
- Main spec: `docs/superpowers/specs/2026-12-17-pivot-design.md`.

## Global Constraints

**Build and tests**
- `"C:/Program Files/dotnet/dotnet.exe" build src/Pivot.App -p:Platform=x64` must give 0 warnings and 0 errors. So must `-c Release`.
- `"C:/Program Files/dotnet/dotnet.exe" test tests/Pivot.Core.Tests` must pass. Set `DOTNET_CLI_TELEMETRY_OPTOUT=1`.
- Core logic is unit-tested. App code has no test project, so keep its logic in Core.

**Storage**
- Favourites live in the `settings` table under key `favourite_teams`, as a JSON array of team ids in the order added. No schema migration.

**Game card**
- About 340×120 at rest, in Plan 7's `CardGridLayout` (min 320, max 440, spacing 12).
- Logos 48 px. Scores at font size 32, SemiBold, tabular numerals.
- The away team's colour comes from the left and the home team's from the right, through `TeamSurfaceLayer.SetGame`.
- The winner's score and name use `TextFillColorPrimaryBrush` and SemiBold. The loser's use `TextFillColorSecondaryBrush` and Normal weight.
- A favourite's game gets a 2 px outline in that favourite's `TeamBrushes.Visible` colour.

**Hover preview**
- Starts after 1.0 s of mouse/pen hover or keyboard focus. The card grows by 1.25× over 150 ms, raised in z-order and in place, without moving its neighbours.
- It grows only when the game's flow is cached. A played game without a cached flow requests one, then grows when the flow arrives if the pointer or focus is still on the card.
- Future games and games whose flow is marked unavailable never grow. Touch never previews.
- Click, Enter, Space and tap open the Game page.

**"Your teams" on Home**
- One card per favourite, in favourites order.
- The card is the favourite's next unscored game if it is live or starts within the next 24 h (and no more than 3 h ago). Otherwise it is the favourite's most recent finished game.
- Two favourites in one game share one card.
- A game shown there is not repeated below it.
- In other Home game lists, games involving a favourite sort first (stable) and carry the outline.

**Standings on Home**
- With favourites: one full conference table for each conference that holds a favourite (East first), with favourites' rows highlighted in their colour.
- Without favourites: today's top-six East and West.

**Colour and accessibility**
- Accent colours come only from `TeamBrushes`/`TeamColors.Visible` and `TeamColors.ForGame`, never raw palette colours.
- Every card keeps a meaningful accessible name, given by `GameRows.AccessibleName`.
- Light, dark and transparency-off must all look right. Keyboard and Narrator use must keep working.

**Scope**
- No new statistics. The Game page's play-by-play and full flow chart stay as they are.

## Review Focus

1. **A corrupt or hand-edited `favourite_teams` value** (not JSON, non-integers, duplicates, zero) is treated as empty or de-duplicated, never a crash. Tested in Task 1.
2. **A favourite with no games at all** (a new install, or a team id with no rows) gets no card, and Home still loads. Tested in Task 3.
3. **A pointer that leaves before the requested flow arrives** means the card does not grow later, and a page that unloaded mid-fetch gets no late update. Tested in Task 2 (a request after `Cancel` is dropped) and Task 5 (the behaviour checks `IsPointerOver || HasFocus` on arrival).
4. **Two favourites, including in different conferences or in the same game**, give one shared card and two standings tables with both rows highlighted. Tested in Task 3.
5. **A card at the grid's left, right or bottom edge, or in a single narrow column**, grows inward and never past the grid's width. Tested in Task 5 (`CardGrowth.Origin`).

---

### Task 1: Favourite teams in Core

**Files:**
- Create: `src/Pivot.Core/Teams/FavouriteTeams.cs`
- Modify: `src/Pivot.Core/ViewModels/TeamViewModel.cs`, `src/Pivot.Core/ViewModels/TeamsViewModel.cs`
- Test: `tests/Pivot.Core.Tests/FavouriteTeamsTests.cs`, `tests/Pivot.Core.Tests/TeamViewModelTests.cs`, `tests/Pivot.Core.Tests/TeamsViewModelTests.cs`

**Interfaces:**
- Produces:
  - `public static class FavouriteTeams` with `public const string SettingKey = "favourite_teams";`.
  - `public static IReadOnlyList<int> Load(PivotDb db)`.
  - `public static IReadOnlyList<int> Set(PivotDb db, int teamId, bool favourite)`, which returns the new list.
  - `TeamViewModel.IsFavourite` (an observable bool) and `public void ToggleFavourite()`.
  - `TeamListItem(..., bool IsFavourite = false)` and `TeamsViewModel.SetFavourite(int teamId, bool favourite)`.

- [ ] **Step 1: Write the failing tests** in `FavouriteTeamsTests.cs`. Use a temp-file db with `Migrate()`, like `HomeViewModelTests`.
  - `Empty_when_unset`: `Load` returns `[]`.
  - `Set_true_appends_in_order_added`: Set 3, then 1, then 2 gives `[3, 1, 2]`.
  - `Set_true_twice_keeps_one`: Set 5 true twice gives `[5]`.
  - `Set_false_removes`: from `[3, 1, 2]`, Set 1 false gives `[3, 2]`. `Load` agrees.
  - `Bad_json_reads_as_empty`: for each value in `"oops"`, `"{}"`, `"[\"a\"]"` and `"[1.5]"`, written with `db.SetSetting(FavouriteTeams.SettingKey, v)`, `Load` returns `[]`.
  - `Duplicates_and_non_positive_ids_are_dropped`: `"[4,4,0,-2,7]"` gives `[4, 7]`.
  - `Set_after_bad_json_starts_fresh`: after `"oops"`, Set 9 true gives `[9]`.

- [ ] **Step 2: Run the tests and check they fail** (`FavouriteTeams` doesn't exist yet).

  Run: `"C:/Program Files/dotnet/dotnet.exe" test tests/Pivot.Core.Tests --filter FavouriteTeamsTests`. Expected: build error.

- [ ] **Step 3: Implement `FavouriteTeams`** in `src/Pivot.Core/Teams/FavouriteTeams.cs`.
  - Read and write with `System.Text.Json` using a source-generated context (`[JsonSerializable(typeof(List<int>))]`), as `RecentSearches` does, so Release trimming keeps working.
  - Any `JsonException` reads as empty.

- [ ] **Step 4: Add favourite state to the Team view model.** Tests in `TeamViewModelTests.cs`:
  - `IsFavourite_reflects_stored_favourites`: favourite the team, `Load`, await `LastLoad`, and `IsFavourite` is true. Another team's page gives false.
  - `ToggleFavourite_writes_and_flips`: after `Load`, `ToggleFavourite()` makes `IsFavourite` true and `FavouriteTeams.Load(db)` contains the id. Toggling again clears both.

  Implementation:
  - `TeamViewModel` reads `FavouriteTeams.Load(db).Contains(teamId)` inside its existing background `Build`, then applies it with the rest of the page's data.
  - `ToggleFavourite()` opens a db on the calling thread (a single settings row), calls `Set` and updates `IsFavourite`.
  - It does nothing when `TeamId == 0`, and it lets database exceptions propagate (the page shows them).

- [ ] **Step 5: Add favourite state to the Teams view model.** Tests in `TeamsViewModelTests.cs`:
  - `Team_items_carry_IsFavourite`: with team A favourited, after `LoadNow()` A's item has `IsFavourite` true and the others false.
  - `SetFavourite_updates_items_and_storage`: `SetFavourite(B, true)` gives a new `Groups` instance in which B's item has `IsFavourite` true, and the db has B.

  Implementation:
  - `TeamListItem` gains `bool IsFavourite = false`.
  - `TeamsViewModel` fills it while building the groups.
  - `SetFavourite` writes on the calling thread, then replaces `Groups` with a copy in which the changed item is replaced via `with`.

- [ ] **Step 6: Run the whole test project and check it passes.**

  Run: `"C:/Program Files/dotnet/dotnet.exe" test tests/Pivot.Core.Tests`. Expected: all pass.

- [ ] **Step 7: Commit.**
  ```bash
  git add src/Pivot.Core/Teams/FavouriteTeams.cs src/Pivot.Core/ViewModels/TeamViewModel.cs src/Pivot.Core/ViewModels/TeamsViewModel.cs tests/Pivot.Core.Tests/FavouriteTeamsTests.cs tests/Pivot.Core.Tests/TeamViewModelTests.cs tests/Pivot.Core.Tests/TeamsViewModelTests.cs
  git commit -m "Favourite teams: stored list, Team and Teams view model state"
  ```

### Task 2: A richer game item, and flows on demand

**Files:**
- Modify:
  - `src/Pivot.Core/ViewModels/GameRows.cs`, `src/Pivot.Core/ViewModels/GamesViewModel.cs` (the `GameListItem` record lives here);
  - `src/Pivot.Core/ViewModels/HomeViewModel.cs`, `src/Pivot.Core/Games/GameDetailsService.cs`;
  - `src/Pivot.App/AppServices.cs` (pass the new constructor arguments).
- Test: `tests/Pivot.Core.Tests/GameRowsTests.cs` (new), `tests/Pivot.Core.Tests/GamesViewModelTests.cs`, `tests/Pivot.Core.Tests/HomeViewModelTests.cs`

**Interfaces:**
- Consumes: `GameDetailsService.GetAsync(string, CancellationToken)`.
- Produces:
  - `GameListItem` gains these optional trailing parameters, all with defaults so existing callers compile:
    - `string AwayName = ""`, `string HomeName = ""`;
    - `bool FlowUnavailable = false`, `int HighlightTeamId = 0`, `DateOnly Date = default`.
  - It also gains a computed `public GameSide? Winner`: null unless `Played` and the scores differ.
  - `public enum GameSide { Away, Home }`, in `GameRows.cs`.
  - `public static bool GameDetailsService.IsUnavailable(GameDetailsState state, DateTimeOffset nowUtc)`: the expiring "no play-by-play" rule, now shared.
  - `GameRows.Build(PivotDb db, GameSummary g, TimeZoneInfo zone, CultureInfo culture, DateTimeOffset nowUtc)`, which fills the names (`GameSummary.AwayName`/`HomeName`, the team's name such as "Raptors"), `Date` and `FlowUnavailable`.
  - `public static bool GameRows.CanPreview(GameListItem g) => g.Played && !g.FlowUnavailable;`
  - `public static string GameRows.AccessibleName(GameListItem g)`.
  - `public Task<bool> GamesViewModel.RequestFlow(string gameId)` and `public Task<bool> HomeViewModel.RequestFlow(string gameId)`.
  - The `GamesViewModel` constructor becomes `(Func<PivotDb> openDb, Func<DateOnly> today, TimeZoneInfo? zone = null, CultureInfo? culture = null, GameDetailsService? details = null, Action<Action>? dispatch = null, TimeProvider? time = null)`.

- [ ] **Step 1: Write the failing tests** in `GameRowsTests.cs`. Build items directly or through a seeded db.
  - `Winner_is_the_higher_score`: away 106, home 108 gives `GameSide.Home`. Away 110, home 99 gives `Away`.
  - `No_winner_when_unplayed_or_level`: `Played: false` gives null.
  - `Build_fills_names_date_and_unavailable`: with a seeded game, the item has `AwayName == "Celtics"`, `HomeName == "Lakers"` and `Date` equal to the game's date.
    - After `db.MarkFlowUnavailable(id, now)`, Build with `nowUtc = now` gives `FlowUnavailable` true.
    - With `nowUtc = now + 31 days` it gives false.
  - `CanPreview_only_for_played_and_available`: (played, available) gives true. (played, unavailable) and (unplayed) give false.
  - `AccessibleName_played`: away "Rockets" 106, home "Raptors" 108, status "Final" gives `"Rockets 106 at Raptors 108, Final, Raptors won"`.
  - `AccessibleName_unplayed`: gives `"Rockets at Raptors, 7:30 PM"`.
  - `AccessibleName_falls_back_to_abbreviations`: with empty names it uses `AwayAbbr`/`HomeAbbr`.

- [ ] **Step 2: Run the tests and check they fail.** Expected: build errors.

- [ ] **Step 3: Implement the item, the shared rule and the names.**
  - Add the fields and `Winner` to `GameListItem`, plus `GameSide`, `CanPreview` and `AccessibleName`.
  - Move HomeViewModel's local `Unavailable` rule into `GameDetailsService.IsUnavailable` and use it from `Build`. `HomeViewModel.Read` uses it for its flow targets.
  - `GameRows.WithFlow` keeps the new fields (it uses `with`).
  - Update every `Build` caller to pass `nowUtc` from its `TimeProvider`.

- [ ] **Step 4: Write the failing on-demand tests.**

  In `GamesViewModelTests.cs`, use the `FakeStatsClient` mappings `HomeViewModelTests` uses (`playbyplayv3`, `boxscoretraditionalv3`):
  - `RequestFlow_fills_the_item_and_returns_true`: a played game with no cached flow. After `Load()`, `await vm.RequestFlow(id)` returns true, and that item in `Games` has a 24-point `Sparkline`.
  - `RequestFlow_for_unplayed_or_unknown_returns_false_without_fetching`: returns false, and `JsonCallCount("playbyplayv3")` is 0.
  - `RequestFlow_marks_unavailable_when_nba_has_none`: set up the fake so the play-by-play comes back empty, as in `GameDetailsServiceTests`' unavailable case. It returns false and the item has `FlowUnavailable` true.
  - `RequestFlow_already_cached_returns_true_without_fetching`.

  In `HomeViewModelTests.cs`:
  - `RequestFlow_fills_a_result`: with `MaxFlowFetches` exhausted, or with the client offline during `Load` and then online, `RequestFlow` fills that result.
  - `RequestFlow_after_Cancel_changes_nothing`: start `RequestFlow`, call `Cancel()` before awaiting, and `Results` is unchanged afterwards.

- [ ] **Step 5: Implement `RequestFlow`** in both view models.
  - Find the item by id in the current list. Return `false` without fetching unless `CanPreview` holds. Return `true` at once if it already has a `Sparkline`.
  - Otherwise `await details.GetAsync(id, ct)`. GamesViewModel uses its own `CancellationTokenSource`, cancelled when `Date` changes. HomeViewModel uses the current load's token and its version.
  - Through `dispatch`, replace the item with `GameRows.WithFlow` when a flow came back, or set `FlowUnavailable = true` when `details.FlowUnavailable`.
  - Return whether the item now has a flow.
  - GamesViewModel with no `details` service always returns false.

- [ ] **Step 6: Wire the services.** In `AppServices.cs`, construct `GamesViewModel` with `GameDetailsService` and the UI dispatch.

- [ ] **Step 7: Run all tests and both builds.** Expected: all pass, and both builds give 0 warnings.

- [ ] **Step 8: Commit.**
  ```bash
  git add -A src/Pivot.Core src/Pivot.App/AppServices.cs tests/Pivot.Core.Tests
  git commit -m "Game items carry names, winner, unavailable flag and accessible name; flows on demand for Games and Home"
  ```

### Task 3: Home with favourites, in Core

**Files:**
- Modify: `src/Pivot.Core/Data/PivotDb.cs`, `src/Pivot.Core/ViewModels/HomeViewModel.cs`
- Test: `tests/Pivot.Core.Tests/GameQueryTests.cs`, `tests/Pivot.Core.Tests/HomeViewModelTests.cs`

**Interfaces:**
- Consumes: `FavouriteTeams.Load` (Task 1). `GameRows.Build` with `nowUtc`, and `GameListItem.HighlightTeamId` (Task 2).
- Produces:
  - `PivotDb.GetUnscoredTeamGames(int teamId, DateOnly from, DateOnly to)`: games without both scores, ordered by date, then tip-off (nulls last), then id.
  - `PivotDb.LatestFinishedTeamGame(int teamId, DateOnly onOrBefore)`: the newest game with both scores, by date then game id descending; null if none.
  - `public sealed record HomeStandings(string Conference, IReadOnlyList<StandingRowVm> Rows)`.
  - On `HomeViewModel`:
    - `YourTeams` (`IReadOnlyList<GameListItem>`) and `Favourites` (`IReadOnlyList<int>`);
    - `Standings` (`IReadOnlyList<HomeStandings>`), which replaces `East` and `West`;
    - `HasFavourites` (bool), `DateText` (string) and `Headline` (string).

- [ ] **Step 1: Write the failing query tests** in `GameQueryTests.cs`.
  - `Unscored_team_games_between_dates_in_order`: of the team's games, the one with both scores and the one outside the range are excluded. A game with a null tip-off sorts after same-day timed games.
  - `Latest_finished_team_game`: picks the newest finished game across seasons, not the newest scheduled one. Returns null for a team with no games.

- [ ] **Step 2: Implement the queries** with the existing `GameSelect`. Run the tests and check they pass.

- [ ] **Step 3: Write the failing Home tests** in `HomeViewModelTests.cs`. Seed games with `StartUtc`/`Status` through `UpsertSchedule`, as `ScheduleTests` does. The fixed clock is `_clock`.
  - `No_favourites_keeps_top_six_east_and_west`:
    - `HasFavourites` is false and `YourTeams` is empty.
    - `Standings` has two entries, "East" then "West", each with at most 6 rows.
    - Rewrite the 7 existing `East`/`West` assertions to use `Standings`.
  - `Your_teams_uses_next_game_within_24_hours`: a favourite with a game 5 h from now and a finished game yesterday gets the upcoming one.
  - `Your_teams_uses_last_result_when_next_game_is_later`: a next game 30 h away gives yesterday's result.
  - `Your_teams_live_game_counts`: a `Status = Live` game that started 4 h ago gives that game.
  - `Your_teams_offseason_shows_last_game_of_latest_season`: with no future games, the result is the latest finished game, even months earlier.
  - `Favourite_without_games_gets_no_card`: favourite an id with no games. `YourTeams` is empty and `ErrorMessage` is null.
  - `Two_favourites_in_one_game_share_a_card`: favourites `[Lal, Bos]` playing each other give one card, with `HighlightTeamId == Lal` (the first in favourites order).
  - `Cards_follow_favourites_order`: favourites `[B, A]` in separate games give B's card first.
  - `Your_teams_games_are_not_repeated`: a game in `YourTeams` is absent from `Results` and `Today`.
  - `Favourite_games_sort_first_and_are_highlighted`: in `Results`, games involving a favourite come first, keeping their relative order, with `HighlightTeamId` set. Other games have 0.
  - `Your_teams_status_carries_the_day_when_not_today`: a result from 8 Feb seen on 10 Feb has `Status == "Final · Sat 8 Feb"`. Use InvariantCulture and format `"ddd d MMM"`. A game today keeps its plain status.
  - `Standings_with_favourites_are_full_conference_tables`:
    - one East favourite gives a single "East" table with all 15 East rows;
    - favourites in both conferences give "East" then "West";
    - `Favourites` lists the ids.
  - `Headline_texts`:
    - with 3 games today: `"3 games today"`; with 1: `"1 game today"`;
    - with none today but results on 8 Feb: `"No games today · latest results 8 Feb"`;
    - with nothing: `"No games synced yet"`;
    - `DateText` for 10 Feb 2025 under InvariantCulture is `"Monday 10 February"`.
  - `Flow_targets_start_with_your_teams`: a favourite's card is an uncached game from 8 Feb, and there are 15 uncached results on 9 Feb, with the client online. After `Load()` completes, `db.GetFlowJson` for the 8 Feb game is not null, and `FlowCalls == 15`, because the cap of 15 leaves the last result unfetched.

- [ ] **Step 4: Run the tests and check they fail.**

- [ ] **Step 5: Implement it in `HomeViewModel.Read` and `Apply`.**
  - **Favourites:** `FavouriteTeams.Load(db)`. `now = _time.GetUtcNow()`. `today = _today()`.
  - **Your teams:** for each favourite, pick its next game: the first `GetUnscoredTeamGames(id, today.AddDays(-1), today.AddDays(2))` item where either
    - `Status == GameStatus.Live`, or
    - `StartUtc` is in `[now − 3 h, now + 24 h]` and `Status != GameStatus.Postponed`.

    If there is none, use `LatestFinishedTeamGame(id, today)`. If that is null too, skip the favourite.
  - **Cards:** de-duplicate by game id, keeping the first. Set `HighlightTeamId` to the first favourite in favourites order that plays in the game. For a card whose date isn't today, append `" · " + date.ToString("ddd d MMM", culture)` to `Status`.
  - **Lists below:** drop Your-teams game ids from `Results` and `Today`. Stable-partition each list so favourites' games come first, setting `HighlightTeamId` the same way.
  - **Standings:**
    - With favourites, conferences come from `GetStandings(season)` rows whose team is a favourite, in the order East, then West. Each table is the full conference, ordered by `ConfRank`.
    - Without favourites, keep the top six of East and West.
    - Empty standings give an empty list.
  - **Flow targets:** played Your-teams cards first, then results, capped at `MaxFlowFetches`.
  - **Headline:** use the count of `GetGamesOn(today)` with the texts the tests pin. Make the "game"/"games" choice and the date formats constants.
  - **Fill:** updates both `YourTeams` and `Results`.
  - **Apply:** sets `HasFavourites = Favourites.Count > 0`.

- [ ] **Step 6: Run all tests and check they pass.**

- [ ] **Step 7: Commit.**
  ```bash
  git add src/Pivot.Core/Data/PivotDb.cs src/Pivot.Core/ViewModels/HomeViewModel.cs tests/Pivot.Core.Tests/GameQueryTests.cs tests/Pivot.Core.Tests/HomeViewModelTests.cs
  git commit -m "Home: Your teams cards, favourites first, favourite conference standings, date and headline"
  ```

### Task 4: The game card, and the Games page as a card grid

**Files:**
- Modify:
  - `src/Pivot.App/Themes/Generic.xaml` and `src/Pivot.App/Controls/Card.cs` (a `Surface` slot and an overlay state layer);
  - `src/Pivot.App/Controls/TeamSurfaceLayer.cs` (a corner radius, and a one-rectangle hard-edged fallback for games);
  - `src/Pivot.App/Views/GamesPage.xaml` and `src/Pivot.App/Views/GamesPage.xaml.cs`.
- Create: `src/Pivot.App/Controls/GameCard.xaml`, `src/Pivot.App/Controls/GameCard.xaml.cs`

**Interfaces:**
- Consumes: `GameListItem`, `GameRows.AccessibleName` and `GameSide` (Task 2).
- Produces:
  - `Card.Surface` (`UIElement`): drawn behind the content, edge to edge inside the border, without the card's padding.
  - `TeamSurfaceLayer.Radius` (double): applied as `RadiusX`/`RadiusY` to its rectangles.
  - `public sealed partial class GameCard : UserControl` with:
    - DP `Game` (`GameListItem`) and DP `HighlightBrush` (`Brush?`);
    - an event `Click` (`RoutedEventHandler`), raised by the inner `Card`.

- [ ] **Step 1: Change `Card`'s template** in `Generic.xaml`.
  - The `Root` Border keeps its background, border and corner radius, with `Padding=0`. It holds a Grid of:
    1. `ContentPresenter x:Name="SurfacePresenter"` with `Content="{TemplateBinding Surface}"`;
    2. `Border x:Name="StateOverlay"` with Background Transparent, `IsHitTestVisible=False` and the same corner radius;
    3. the content presenter, with `Margin="{TemplateBinding Padding}"`.
  - The PointerOver and Pressed states set `StateOverlay.Background` to `SubtleFillColorSecondaryBrush` and `SubtleFillColorTertiaryBrush`, instead of changing `Root.Background`. This way hover shows over a team surface too, and every card hovers the same way.
  - Add the `Surface` DP to `Card.cs` (`typeof(UIElement)`, default null).

- [ ] **Step 2: Change `TeamSurfaceLayer`.**
  - Add a `Radius` DP that sets `RadiusX`/`RadiusY` on its rectangles.
  - Replace the two half rectangles of the transparency-off game fallback with one rectangle: a `LinearGradientBrush` with stops away@0, away@0.5, home@0.5 and home@1, using `spec.Fallbacks`. That is two solid halves, so it can't band, and there is no seam to round.
  - Update the class summary.

- [ ] **Step 3: Build `GameCard`.**
  - The root is a `controls:Card` with `IsClickable=True`, `Padding="16,12"`, `MinHeight=120`, and `AutomationProperties.Name` from `GameRows.AccessibleName(Game)`.
  - Its `Surface` is a `TeamSurfaceLayer` with `Radius=7`, set with `SetGame(HomeTeamId, AwayTeamId, Season)` whenever `Game` changes.
  - Content is a Grid with columns `*`, `Auto`, `*`:
    - **Away block** (left-aligned): `TeamLogo` 48 above the away name (`CaptionTextBlockStyle`, trimmed, centred under the logo, block width 72).
    - **Centre:** away score, then `"@"` (Subtitle, secondary), then home score, all on one line. Under that, the status text (Caption, secondary).
    - **Home block:** mirrors the away block, right-aligned.
  - Scores use the Global Constraints style. The winner and loser styling follows `Winner`. An unplayed game shows no scores, only `"@"`.
  - **Preview area:** a `Sparkline` (`Height=28`, stretching across the centre column, `Opacity=0`) is stacked in the same cell as the status. The preview (Task 5) cross-fades them.
  - `HighlightBrush` sets the Card's `BorderBrush` and a `BorderThickness` of 2. When null, it restores the style's default (call `ClearValue`).
  - On a theme change (`ActualThemeChanged`), re-apply the surface and the highlight. The page supplies the highlight brush per theme.
  - `Click` forwards the inner Card's `Click`.

- [ ] **Step 4: Make the Games page a card grid.**
  - Replace the `ListView` and `PageColumn` with a `ScrollViewer` holding an `ItemsRepeater`. It uses `CardGridLayout`, its `ItemTemplate` is a `GameCard` bound to the `GameListItem`, and it has `AutomationProperties.Name="Games on this day"`.
  - The title, the previous/next buttons and the date picker stay in the page header row, unchanged.
  - Keep `ScrollRestore` working: point it at the new ScrollViewer.
  - A card click opens `Game` with the item's id.
  - Delete `GameRowItem` and `GamesPage.Item` once `HomePage` no longer uses them (Task 6). Until then, leave them in place.

- [ ] **Step 5: Build** both configurations with 0 warnings. **Run** the tests.

- [ ] **Step 6: Commit.**
  ```bash
  git add -A src/Pivot.App
  git commit -m "GameCard with team surface, winner emphasis and highlight outline; Games page as a card grid; Card surface slot and overlay states"
  ```

### Task 5: The hover and focus preview

**Files:**
- Create: `src/Pivot.Core/Layout/CardGrowth.cs`, `src/Pivot.App/Controls/CardPreview.cs`
- Modify: `src/Pivot.App/Controls/GameCard.xaml.cs`, `src/Pivot.App/Views/GamesPage.xaml.cs`
- Test: `tests/Pivot.Core.Tests/CardGrowthTests.cs`

**Interfaces:**
- Consumes:
  - `GameRows.CanPreview` and `GamesViewModel.RequestFlow` (Task 2);
  - `GameCard` (Task 4).
- Produces:
  - `public static class CardGrowth`:
    - `public const double Scale = 1.25;`
    - `public static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);`
    - `public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(150);`
    - `public static (double X, double Y) Origin(double left, double top, double width, double height, double gridWidth, double gridHeight, double scale = Scale)`.
  - `GameCard.FlowWanted`: an event with the game id, raised when the preview wants a flow it doesn't have.
  - `HomePage` subscribes to `FlowWanted` the same way (Task 6).

- [ ] **Step 1: Write the failing tests** in `CardGrowthTests.cs`, for a 300×120 card at the default scale:
  - `Middle_card_grows_from_its_centre`: left 312, top 132, grid 936×600 gives `(0.5, 0.5)`.
  - `Left_column_grows_rightwards`: left 0 gives X `0`.
  - `Right_column_grows_leftwards`: left 636, grid width 936 (flush right) gives X `1`.
  - `Near_left_edge_shifts_partly`: left 20 gives X = 20 / (300·0.25) ≈ `0.2667`, with tolerance 1e-4.
  - `Bottom_row_grows_upwards`: top 480, grid height 600 (flush bottom) gives Y `1`.
  - `Top_row_may_grow_upwards_freely`: top 0, grid height 600 gives Y `0.5`. The top edge doesn't constrain.
  - `Grid_narrower_than_grown_card_grows_from_centre`: left 0, width 300, grid width 300 gives X `0.5`.

- [ ] **Step 2: Run the tests and check they fail.**

- [ ] **Step 3: Implement `Origin`.** With `e = scale − 1`:
  - **Horizontal:** `lo = 1 − (gridWidth − left − width) / (width·e)` and `hi = left / (width·e)`. X = `0.5` clamped into `[lo, hi]`, then into `[0, 1]`. If `lo > hi`, X = `0.5`.
  - **Vertical:** only the bottom edge binds: `lo = 1 − (gridHeight − top − height) / (height·e)`, and Y = `clamp(max(0.5, lo), 0, 1)`.
  - A width or height of 0 or less gives `(0.5, 0.5)`.

  Run the tests and check they pass.

- [ ] **Step 4: Implement `CardPreview`.** It is a small helper class owned by each `GameCard`. Behaviour:
  - **Arming:**
    - `PointerEntered` arms a 1 s `DispatcherQueueTimer` unless `e.Pointer.PointerDeviceType == Touch`.
    - `GotFocus` arms it only when the focus state is `Keyboard`.
    - `PointerExited`, `LostFocus`, `PointerCanceled`, `Unloaded` and a click all disarm and shrink.
  - **When the timer fires:**
    - If `!GameRows.CanPreview(Game)`, do nothing.
    - Else if `Game.Sparkline` is null, raise `FlowWanted` and remember that the preview is pending.
    - Else grow.
  - **Pending:** when `Game` changes and the preview is pending, grow if the new item has a sparkline and the card still has the pointer or keyboard focus. Otherwise drop the pending state.
  - **Grow:**
    - Set `Canvas.ZIndex = 1` on the card (the repeater's child).
    - Compute the origin with `CardGrowth.Origin`, from the card's bounds relative to its parent `ItemsRepeater` (`TransformToVisual`) and the repeater's `ActualWidth`/`ActualHeight`.
    - Set it as `RenderTransformOrigin`, then animate a `ScaleTransform` to 1.25 and cross-fade status → sparkline over `CardGrowth.Duration`.
    - With `UISettings.AnimationsEnabled` false, set the end values without animating.
  - **Shrink:** the reverse. `ZIndex` goes back to 0 when the shrink completes.
  - **Keyboard:** the sparkline's accessible name is already set by `Sparkline`. While grown, set the card's `AutomationProperties.HelpText` to it, so Narrator reads the final margin.

- [ ] **Step 5: Wire the Games page.** Its `GameCard.FlowWanted` handler calls `ViewModel.RequestFlow(id)`, discarding the task (`RequestFlow` never throws). The resulting `Games` change re-binds the card's `Game`, which completes the pending preview.

- [ ] **Step 6: Build** with 0 warnings and **run** the tests.

- [ ] **Step 7: Commit.**
  ```bash
  git add src/Pivot.Core/Layout/CardGrowth.cs tests/Pivot.Core.Tests/CardGrowthTests.cs src/Pivot.App/Controls/CardPreview.cs src/Pivot.App/Controls/GameCard.xaml.cs src/Pivot.App/Views/GamesPage.xaml.cs
  git commit -m "Game card preview: grows in place after a second of hover or keyboard focus and shows the flow"
  ```

### Task 6: The Home page

**Files:**
- Modify: `src/Pivot.App/Views/HomePage.xaml`, `src/Pivot.App/Views/HomePage.xaml.cs`, `src/Pivot.App/Views/GamesPage.xaml.cs` (delete `GameRowItem` and `Item`)

**Interfaces:**
- Consumes:
  - `HomeViewModel.YourTeams`, `Results`, `Today`, `Standings`, `Favourites`, `HasFavourites`, `DateText`, `Headline` and `RequestFlow` (Tasks 2 and 3);
  - `GameCard` and `FlowWanted` (Tasks 4 and 5).

- [ ] **Step 1: The header.**
  - Remove the "Home" title. In its place put one compact row: `DateText` (Subtitle) and `Headline` (Body, secondary) on one line, with `Space8` between them.
  - Keep the `ErrorBar` below it.
  - Remove `PageColumn` and `ResponsiveColumns` from this page.

- [ ] **Step 2: The sections.** They stack vertically in one `ScrollViewer`, `Space24` apart. Each has a `SubtitleTextBlockStyle` title and, where today's page has one, its "See all" link.
  1. **Your teams:** an `ItemsRepeater` with `CardGridLayout` of `GameCard`s. If `IsLoaded && !HasFavourites`, show instead a small Card with the text `"Pin your favourite teams here: open a team and press the star."` and a `HyperlinkButton` "Browse teams" that goes to `Teams`. Hide the whole section when there are favourites but no cards.
  2. **Latest results — {d MMM}:** a card grid, keeping today's title and its "See all" (to Games, on that day).
  3. **Today:** a card grid, hidden when empty.
  4. **Standings and saved:** one `CardGridLayout` repeater (`MinItemWidth=360`, `MaxItemWidth=560`). It has one non-clickable Card per `HomeStandings` (a title, then the existing standing row template), then one Card for "Saved comparisons" with today's list, empty text and "See all".
- **Highlighted standings rows:** a row whose `TeamId` is in `Favourites` gets:
  - a 3 px left bar in `TeamBrushes.Visible(teamId, season, ActualTheme)`;
  - a background of the same colour at `Opacity` 0.12;
  - `", favourite"` appended to its accessible name.

  Build these brushes in code-behind, and rebuild them on `ActualThemeChanged`.

- [ ] **Step 3: Highlights and updates.**
  - Each `GameCard`'s `HighlightBrush` comes from `TeamBrushes.Visible(item.HighlightTeamId, item.Season, ActualTheme)` when `HighlightTeamId != 0`.
  - Keep the "touch as little as possible" update: replace only the changed items when the ids match, so cards keep focus and their preview state as sparklines arrive. Do this for each card list, over `ObservableCollection<GameListItem>`.
  - `FlowWanted` calls `ViewModel.RequestFlow(id)`.

- [ ] **Step 4: Remove the old row type.** Delete `GameRowItem` and `GamesPage.Item`. Check with `grep -rn "GameRowItem\|GamesPage.Item" src` that no references remain.

- [ ] **Step 5: Build** with 0 warnings and **run** the tests.

- [ ] **Step 6: Commit.**
  ```bash
  git add -A src/Pivot.App/Views
  git commit -m "Home: compact date and headline, Your teams, card grids, favourite standings and saved comparisons as cards"
  ```

### Task 7: Favourite stars on the Team page and the Teams cards

**Files:**
- Modify: `src/Pivot.App/Views/TeamPage.xaml`, `src/Pivot.App/Views/TeamPage.xaml.cs`, `src/Pivot.App/Views/TeamsPage.xaml`, `src/Pivot.App/Views/TeamsPage.xaml.cs`

**Interfaces:**
- Consumes: `TeamViewModel.IsFavourite`/`ToggleFavourite()` and `TeamsViewModel.SetFavourite` (Task 1).

- [ ] **Step 1: The Team page header.**
  - Put a star `Button` (transparent style, 40×40) right after the title, in the header's name column. Its glyph is `E734` when not a favourite and `E735` (filled, in `AccentTextFillColorPrimaryBrush`) when it is.
  - Tooltip and `AutomationProperties.Name`: "Add to favourites" / "Remove from favourites".
  - Clicking calls `ToggleFavourite()`. A failure goes to `ErrorBar` ("Couldn't change favourites").
  - Re-render the star on `IsFavourite` changes.

- [ ] **Step 2: The Teams cards.**
  - Add a star button to the card template: top right, 32×32, glyphs as above.
  - It handles its own click: `Button` marks the pointer press as handled, so `Card.OnPointerPressed` doesn't click the card.
  - Clicking calls `ViewModel.SetFavourite(id, !isFavourite)`. `TeamTileItem` gains `bool IsFavourite`, filled from `TeamListItem`.
  - The card's `AutomationName` gains `", favourite"` when set.
  - The page rebuilds its groups from the new `Groups`, the same way a sync does today. If that loses keyboard focus on the star, move focus back to the same team's star after the rebuild, found by `Tag`.

- [ ] **Step 3: Build** with 0 warnings and **run** the tests.

- [ ] **Step 4: Commit.**
  ```bash
  git add src/Pivot.App/Views/TeamPage.xaml src/Pivot.App/Views/TeamPage.xaml.cs src/Pivot.App/Views/TeamsPage.xaml src/Pivot.App/Views/TeamsPage.xaml.cs
  git commit -m "Favourite star on the Team page header and on Teams cards"
  ```

### Task 8: The Game page header and the box score colours

**Files:**
- Create: `src/Pivot.Core/Teams/TeamBand.cs`
- Modify: `src/Pivot.App/Views/GamePage.xaml`, `src/Pivot.App/Views/GamePage.xaml.cs`
- Test: `tests/Pivot.Core.Tests/TeamBandTests.cs`

**Interfaces:**
- Consumes: `TeamColors.ForGame`, `TeamSurface.Blend`/`DarkBase`/`LightBase`, `TeamColors.Contrast`, and Plan 7's `Card`/`TeamSurfaceLayer`.
- Produces: `public static class TeamBand` with `public static Rgb Fill(Rgb accent, bool dark)`. This is the band's solid colour: the accent blended onto the theme base at an alpha that starts at 0.30 and drops by 0.01 until the theme's body text (white in dark, black in light) has at least 4.5:1 contrast.

- [ ] **Step 1: Write the failing tests** in `TeamBandTests.cs`.
  - `Every_team_band_keeps_text_readable`: for every team id in the palette (for example the ids used in `TeamColorsTests`), in both themes, `TeamColors.Contrast(text, TeamBand.Fill(TeamColors.Visible(id, "2024-25", base), dark)) >= 4.5`.
  - `Band_is_tinted`: for Boston green in dark mode, the fill is not equal to `TeamSurface.DarkBase`.
  - `Starts_at_030_when_that_already_passes`: for a mid-grey accent `#808080` in dark mode, where 0.30 already passes, `Fill == TeamSurface.Blend(accent, 0.30, TeamSurface.DarkBase)`.

- [ ] **Step 2: Implement `TeamBand`.** Run the tests and check they pass.

- [ ] **Step 3: The header, in the game card's arrangement but bigger and shorter.**
  - Replace the header `Border` with a `controls:Card` (not clickable). Its `Surface` is a second `TeamSurfaceLayer`, given `SetGame` and `Radius=7`.
  - Columns `*`, `Auto`, `*`:
    - **Away block** (right-aligned towards the score): `TeamLogo` 64, with the away name `HyperlinkButton` under it.
    - **Centre:** away score, then `"–"` (or `"@"` if unplayed), then home score, at font size 56 SemiBold tabular, with winner and loser styling as on the card. `SubTextBlock` goes under the centre.
    - **Home block:** mirrors the away block.
  - Remove the `AwayAbbrText` and `HomeAbbrText` rows. Keep the names' automation names.
  - The page's full-page `Surface` layer stays.

- [ ] **Step 4: The box score cards.**
  - `BoxTeamItem` gains `Brush Accent` and `Brush Band`.
    - `Accent` comes from `TeamBrushes.ForGame` (away or home by `TeamId`), so the two teams stay distinct.
    - `Band` is `new SolidColorBrush(TeamBand.Fill(accentRgb, dark))`.
  - The card's top is a band `Border`: background `Band`, corner radius 8,8,0,0, padding 16,10, with the card's own padding removed at the top. The band holds `TeamLogo` 24 and the team name link (BodyStrong).
  - The column header's bottom divider becomes 2 px in `Accent`. The totals row's top border also uses `Accent`.
  - `RenderBox` builds the brushes for the current `ActualTheme`. `ActualThemeChanged` calls `RenderBox()` again.
  - To get the accent's `Rgb`, use the `TeamColors.ForGame` result directly: add an `Rgb`-returning helper next to `TeamBrushes.ForGame` in `TeamBrushes.cs` if needed.

- [ ] **Step 5: Build** both configurations with 0 warnings and **run** the tests.

- [ ] **Step 6: Commit.**
  ```bash
  git add src/Pivot.Core/Teams/TeamBand.cs tests/Pivot.Core.Tests/TeamBandTests.cs src/Pivot.App/Views/GamePage.xaml src/Pivot.App/Views/GamePage.xaml.cs src/Pivot.App/Controls/TeamBrushes.cs
  git commit -m "Game page: card-style header with bigger logos and score; box scores with team colour bands and accents"
  ```

## Calls made in this plan (owner can overrule)

- **Card names:** cards show team names ("Rockets", "Raptors"), not cities. This avoids two "Los Angeles" cards, and names are already in `GameSummary`.
- **Card layout:** each name sits under its logo, so a 320 px card fits logo, name, both scores and "@" on one line without trimming the scores. The left-to-right order matches the owner's format.
- **Your-teams day:** a "Your teams" card from another day shows its day in the status line ("Final · Sat 8 Feb"), so it's clear it isn't today's game.
- **Live window:** a next game counts as "within 24 hours" from 3 h before tip-off, or whenever it is live. That way a game in progress stays pinned.
- **Shared card outline:** a game between two favourites uses the outline of the favourite added first.
- **Headline:** the Home headline is the number of games today. On a day without games it names the latest results day.
- **Hover states:** all cards now hover and press with a translucent overlay (`SubtleFillColorSecondary`/`Tertiary`) instead of changing their fill. Hover then reads the same on plain cards and on team-coloured ones. This supersedes Plan 7's card brushes.
- **Per-card acrylic:** each game card uses an in-app acrylic `TeamSurfaceLayer`, at most about 15 on a day. The owner's F5 check covers scrolling smoothness. If it stutters, Plan 9 switches cards to the texture fallback the spec allows.
- **Box score bands:** they are solid, contrast-checked tints rather than acrylic. They sit inside the page's acrylic, and a solid colour can't band.
