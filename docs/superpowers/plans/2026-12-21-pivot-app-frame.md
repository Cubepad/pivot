# Pivot Plan 7: App Frame and Design System Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give Pivot a frame like the Microsoft Store's:
- search centred in the title bar, with recent searches;
- a fixed icon rail;
- sync status at the top right;
- the same transition on every page;
- instant logos after the first load;
- headshots with no initials showing through;
- the shared pieces Plans 8 and 9 build on: spacing, a Card, a card grid, and a banding-free acrylic team surface.

**Architecture:**
- **Core** owns the testable logic:
  - the recent-searches list, kept in `settings`;
  - a small LRU cache;
  - the card-grid column maths;
  - initials;
  - team-surface colours with their contrast rules;
  - which transition a navigation uses.
- **App** owns:
  - the title bar layout and the rail;
  - an in-memory image layer in `ImageLoader`;
  - a `Headshot` control, which replaces `PersonPicture` with the attached `Headshots.PlayerId`;
  - `Card`, `CardGridLayout` and `TeamSurface`, which replaces `TeamWashLayer`.
- **Data:** there is no schema change. Recent searches use the existing `settings` table.

**Tech Stack:** C#/.NET 10, WinUI 3 (Windows App SDK 2.7.2, packaged), CommunityToolkit.Mvvm 8.4.2, Microsoft.Data.Sqlite, xUnit.

**Spec:**
- `docs/superpowers/specs/2026-12-21-pivot-ui-redesign-design.md`: "Plan 7", "Approaches considered" and "Calls made before planning";
- `docs/superpowers/specs/2026-12-17-pivot-design.md` for everything else.

## Global Constraints

- **Build and tests:**
  - Tests: `dotnet test tests/Pivot.Core.Tests` (636 pass at the start).
  - The app builds with `dotnet build src/Pivot.App -p:Platform=x64` and must end with **0 warnings, 0 errors** after every task.
  - dotnet is `"C:\Program Files\dotnet\dotnet.exe"`, with `DOTNET_CLI_TELEMETRY_OPTOUT=1`.
- **Threading:**
  - Database reads and disk image reads run off the UI thread.
  - A `PivotDb` is never shared across threads; each operation opens its own through `Func<PivotDb>`.
  - UI objects such as `ImageSource` are created and cached only on the UI thread.
- **Search box:**
  - It sits centred in the title bar, **600 px** wide at most, and shrinks with the window.
  - The placeholder stays `"Search players, teams and games"`.
- **Recent searches:**
  - The last **8** chosen results, newest first, with no duplicates.
  - Stored as JSON in `settings` under key **`recent_searches`**.
  - They show when the box gets focus while empty, under a "Recent" header. Typing 2 or more characters replaces them with live results, as today.
- **Rail:**
  - Six items in this order: Home, Games, Standings, Teams, Compare, Saved. Settings sits at the bottom.
  - Each item has its icon above a short label.
  - The pane is **76 px** wide with no expand or collapse toggle, and it never changes mode at any window width.
- **Sync status:**
  - It sits at the right of the title bar, before the caption buttons: a 16 px spinner while syncing, a single status line ("Syncing…" while syncing, otherwise `LastUpdatedText`), and the refresh button.
  - The full status text is the tooltip.
  - The sync error `InfoBar` stays at the top of the content.
- **Transitions:**
  - A rail item uses `EntranceNavigationTransitionInfo`.
  - Opening a Player, Team, Game or TeamCompare page uses `DrillInNavigationTransitionInfo`.
  - Back and Forward stay suppressed, as today.
- **Image memory:**
  - Decoded `ImageSource`s are kept in an LRU of **400** entries, keyed by `ImageKey`, on the UI thread.
  - A hit applies at once, with no placeholder and no fade.
- **Spacing scale**, as `x:Double` resources in `App.xaml`: `Space4`=4, `Space8`=8, `Space12`=12, `Space16`=16, `Space24`=24, `Space32`=32.
- **Card:**
  - Corner radius **8**, a 1 px `CardStrokeColorDefaultBrush` border, background `CardBackgroundFillColorDefaultBrush`, padding 16.
  - Pointer-over background `CardBackgroundFillColorSecondaryBrush`; pressed background `SubtleFillColorTertiaryBrush`.
  - It shows the system focus visual on keyboard focus.
- **Card grid:**
  - Minimum card width **320**, maximum **440**, spacing **12**.
  - Columns = `max(1, floor((available + 12) / (320 + 12)))`. Card width = `min(440, (available − 12·(columns − 1)) / columns)`. The grid is left-aligned.
- **Team surface:**
  - The team colours sit under an in-app `AcrylicBrush` with the theme's base colour as the tint (`#202020` dark, `#F3F3F3` light) at a tint opacity of **0.55**.
  - The underlying colour stops start at alpha **0.45**. The alpha is lowered in steps of 0.01 until the effective blended colour gives body text contrast **≥ 4.5:1**: white in dark, black in light.
  - The effective blended colour is `Blend(colour, alpha × (1 − 0.55), base)`.
  - `FallbackColor` is that effective colour as a solid. For a game it is two solids, away on the left half and home on the right. The fallback is used when transparency effects are off or the window is inactive.
  - Colours come from `TeamColors.Visible` and `TeamColors.ForGame`, never raw primaries.
- **Width cap:** `PageColumn` stays in Plan 7. Plans 8 and 9 remove it as they redo each page (see Notes on choices).

## Review Focus

1. **Recent searches when the setting is missing, corrupt, or names something that no longer exists,** such as a player or game missing after a database reset. Expect:
   - an empty or partial list, never a crash;
   - opening a stale item shows that page's own "not found" state.

   *Task 1 tests corrupt and missing JSON. Task 3 opens stale items through the normal pages.*
2. **A narrow window, down to the app's minimum width.** Expect:
   - the search box shrinks but stays usable;
   - the status line trims with an ellipsis;
   - the title bar stays draggable between its controls;
   - the rail stays fixed and never collapses to a hamburger menu.

   *Task 3 sets `PaneDisplayMode` explicitly and the title bar layout. The reviewer checks it by reading.*
3. **Recycled rows with the memory cache.** A cached source is still applied only when the control's current key matches. Seattle before 2008 never gets a Thunder logo from the cache, because the key comes from `ImageKeys.Logo`, which returns null for it. *Task 2 tests `LruCache`. The guard is checked by reading `ImageLoader`.*
4. **Team surface contrast for every team in both themes,** including near-black teams (Brooklyn, San Antonio) and very light ones, and the fallback colour. Text must always pass 4.5:1. *Task 6 tests all 30 teams plus Seattle in both themes, for team and game surfaces.*
5. **Keyboard only:**
   - Tab reaches the title bar search, the rail items and the refresh button.
   - Focusing the empty search box opens recents, and arrow keys plus Enter open one.
   - A `Card` with `IsClickable` responds to Enter and Space.

   *Tasks 3 and 5 cover these; the reviewer reads the handlers.*

---

### Task 1: Recent searches (Core)

**Files:**
- Create: `src/Pivot.Core/Search/RecentSearches.cs`
- Test: `tests/Pivot.Core.Tests/RecentSearchesTests.cs`

**Interfaces:**
- Consumes: `PivotDb.GetSetting(string)` and `PivotDb.SetSetting(string, string)`.
- Produces:
  - `public enum RecentKind { Team, Game, Day, Player }`
  - `public sealed record RecentSearch(RecentKind Kind, string Id, string Season, string Text, string Detail)`. `Id` is the team id, game id, `yyyy-MM-dd` date or player id, as a string. `Season` is set for teams and is `""` otherwise.
  - `public static class RecentSearches`, with `const int Max = 8`, `const string SettingKey = "recent_searches"` and these methods:
    - `IReadOnlyList<RecentSearch> Load(PivotDb db)`;
    - `IReadOnlyList<RecentSearch> Add(PivotDb db, RecentSearch item)`, which saves and returns the new list.

- [ ] **Step 1: Write the failing tests** in `RecentSearchesTests`, against an in-memory `PivotDb` as other tests use:
  - `Load_with_no_setting_is_empty`
  - `Add_puts_newest_first`: add A then B, and `Load` returns `[B, A]`.
  - `Adding_an_existing_item_moves_it_to_the_front_without_duplicating`: the identity is (Kind, Id, Season). Text may differ, and the new Text wins.
  - `More_than_eight_drops_the_oldest`: add 9 items, then the count is 8 and the first added is gone.
  - `Corrupt_json_loads_as_empty_and_add_still_works`: `SetSetting("recent_searches", "{not json")`, then `Load` is empty, and `Add` returns one item.
  - `Every_kind_round_trips`: one of each kind, with all fields equal after `Load`.
- [ ] **Step 2: Run them** with `dotnet test tests/Pivot.Core.Tests --filter RecentSearchesTests`. Expected: they FAIL to compile, because `RecentSearches` doesn't exist.
- [ ] **Step 3: Implement.** Use `System.Text.Json` with the enum as a string, through a source-generated `JsonSerializerContext`, as the app is trimmed. Any `JsonException` gives an empty list.
- [ ] **Step 4: Run the full suite.** Expected: all pass.
- [ ] **Step 5: Commit** "Recent searches in settings".

### Task 2: Instant images from memory

**Files:**
- Create: `src/Pivot.Core/Images/LruCache.cs`
- Test: `tests/Pivot.Core.Tests/LruCacheTests.cs`
- Modify: `src/Pivot.App/Controls/ImageLoader.cs`, `src/Pivot.App/App.xaml.cs`

**Interfaces:**
- Produces:
  - `public sealed class LruCache<TKey, TValue>(int capacity) where TKey : notnull`, which is not thread-safe, with:
    - `bool TryGet(TKey key, out TValue value)`, where a hit makes the entry the newest;
    - `void Set(TKey key, TValue value)`, which adds or replaces the entry, makes it the newest, and evicts the oldest when over capacity;
    - `int Count`.
  - A capacity below 1 throws `ArgumentOutOfRangeException`.
- Consumes: `ImageKeys.Logo(teamId, season)` and `ImageKey` from Plan 6.

- [ ] **Step 1: Write the failing tests:**
  - `Set_beyond_capacity_evicts_the_least_recently_used`: capacity 2, set a, b and c, then a is gone and b and c remain.
  - `TryGet_refreshes_recency`: capacity 2, set a and b, `TryGet(a)`, set c, then b is gone.
  - `Set_existing_key_replaces_value_without_growing`
  - `Capacity_below_one_throws`
- [ ] **Step 2: Run** with `--filter LruCacheTests`. Expected: FAIL to compile.
- [ ] **Step 3: Implement `LruCache`** with a `Dictionary` plus a `LinkedList`.
- [ ] **Step 4: Wire `ImageLoader`.**
  - Add a static `LruCache<ImageKey, ImageSource>(400)`, touched only on the UI thread.
  - In `Load`, after the same-key early return, a cache hit calls `apply(source, false)` straight away. It sets `_applied = true` and never shows the placeholder.
  - `ApplyAsync` stores each source it decodes.
  - The version and key guards stay exactly as they are.
- [ ] **Step 5: Warm the logos.** Add `App.WarmLogos(string season)`. It runs on the UI thread after the first successful sync of a session, and at start-up when a synced season exists. For each team in that season, it decodes the cached logo file into the memory cache, yielding to the dispatcher between teams at low priority.
  - It decodes only files already on disk, using the same off-thread read as `ImageLoader`, and never downloads.
  - Expose the decode path from `ImageLoader` as an `internal static` helper rather than duplicating it.
- [ ] **Step 6: Build and run the full suite.** Expected: 0 warnings, and all tests pass.
- [ ] **Step 7: Commit** "Keep decoded images in memory; warm current logos".

### Task 3: Title bar search, recents, rail and sync status

**Files:**
- Modify: `src/Pivot.App/MainWindow.xaml`, `src/Pivot.App/MainWindow.xaml.cs`, `src/Pivot.App/SearchRows.cs`

**Interfaces:**
- Consumes: `RecentSearches` and `RecentSearch` (Task 1); `ShellViewModel`'s `IsSyncing`, `SyncStatusText`, `LastUpdatedText` and `CanRefresh`; `Navigator.Go`.
- Produces:
  - `SearchRow.ToRecent()`, which returns `RecentSearch?` for team, game, day and player rows, and null for headers and empty rows.
  - `SearchRecentRow(RecentSearch Recent) : SearchRow`, with `Open` by kind:
    - Team → `Go("Team", new TeamRef(int.Parse(Id), Season))`;
    - Game → `Go("Game", Id)`;
    - Day → `Go("Games", DateOnly.ParseExact(Id, "yyyy-MM-dd"))`;
    - Player → `Go("Player", int.Parse(Id))`.
  - Its template shows a history glyph (`E81C`), `Text`, and `Detail` in the secondary colour.

- [ ] **Step 1: Search moves to the title bar.**
  - Move the `AutoSuggestBox` from `NavigationView.AutoSuggestBox` into `TitleBar.Content`, with `MaxWidth=600`, stretching, and centred.
  - Keep every existing handler and template.
  - Make sure the box is interactive inside the title bar, and the title bar is still draggable around it.
- [ ] **Step 2: Recents.**
  - On `GotFocus` with empty text, load the recents off the UI thread. Then show `[SearchHeaderRow("Recent"), …SearchRecentRow]` and open the list (`IsSuggestionListOpen = true`).
  - With no recents, show nothing.
  - Use `_searchVersion` so a recents load never overwrites live results that arrive later.
  - In `QuerySubmitted`, when a row is opened, call `RecentSearches.Add` off the UI thread with `row.ToRecent()`. A `SearchRecentRow` re-adds its own `Recent` so it moves to the front.
  - Clearing the text back to empty while focused shows the recents again.
- [ ] **Step 3: Rail.**
  - Set `PaneDisplayMode="Left"`, `IsPaneToggleButtonVisible="False"`, `IsPaneOpen="True"` and `OpenPaneLength="76"`.
  - The order is Home, Games, Standings, Teams, Compare, Saved.
  - Each item's content is a vertical stack: a 20 px `FontIcon` above a 12 px caption label, centred, about 60 px tall. The item's `AutomationProperties.Name` is the label.
  - Keep the existing icons' glyphs. Settings gets the same layout.
  - If `NavigationView` can't hold this layout at every width, replace it with a custom rail control with the same items, selection indicator, arrow-key behaviour and the `Navigator.Attach` contract. Record the decision in the report.
- [ ] **Step 4: Sync status.**
  - Move the `PaneFooter` contents into `TitleBar.RightHeader`: the spinner, one trimming status line of at most about 200 px that shows the full text as a tooltip, and the refresh button.
  - Delete the `PaneFooter`.
- [ ] **Step 5: Build.** Expected: 0 warnings, and the full suite passes.
- [ ] **Step 6: Commit** "Store-style frame: title bar search with recents, fixed rail, sync status top right".

### Task 4: Transitions and headshots without initials

**Files:**
- Create: `src/Pivot.Core/Navigation/NavTransitions.cs`, `src/Pivot.Core/Players/Initials.cs`, `src/Pivot.App/Controls/Headshot.xaml(.cs)`
- Test: `tests/Pivot.Core.Tests/NavTransitionsTests.cs`, `tests/Pivot.Core.Tests/InitialsTests.cs`
- Modify: `src/Pivot.App/Navigator.cs`, every view with a `PersonPicture` (`MainWindow.xaml`, `ComparePage.xaml` and any others `grep` finds)
- Delete: `src/Pivot.App/Controls/Headshots.cs`

**Interfaces:**
- Produces:
  - `public enum NavTransition { None, Entrance, DrillIn }`
  - `public static NavTransition NavTransitions.For(string tag, bool travel)`. `travel` (Back or Forward) gives `None`. Home, Games, Standings, Teams, Compare, Saved and Settings give `Entrance`. Player, Team, Game and TeamCompare give `DrillIn`. Anything else gives `Entrance`.
  - `public static string Initials.From(string name)`: the first letter of the first word and the first letter of the last word, upper-cased. One word gives one letter. Blank gives `""`.
  - `Headshot : UserControl`, with dependency properties `PlayerId` (int), `DisplayName` (string) and `Size` (double, default 32). It is a circle showing `Initials.From(DisplayName)` on `ControlFillColorSecondaryBrush`. When the image applies, the initials are **collapsed** and the photo fills the circle through an `ImageBrush` with `Stretch=UniformToFill`. It uses `ImageLoader` with `ImageKeys.Headshot(PlayerId)`. Its `AutomationProperties.AccessibilityView` is `Raw`.

- [ ] **Step 1: Write the failing tests:**
  - `NavTransitionsTests`: one case for each tag listed above in both travel states, and an unknown tag.
  - `InitialsTests`:
    - "LeBron James" → "LJ";
    - "Shaquille O'Neal" → "SO";
    - "Nenê" → "N";
    - "  " → "";
    - "Karl-Anthony Towns" → "KT".
- [ ] **Step 2: Run them.** Expected: FAIL to compile.
- [ ] **Step 3: Implement both, then run.** Expected: PASS.
- [ ] **Step 4: Navigator.** Map the `NavTransition` to the transition info in `Navigate` and `Travel`.
- [ ] **Step 5: Find out why Compare and Teams show no entrance animation.** Check whether their content is built after the frame's transition has already run: in `Loaded`, after an await, or by swapping the root. Fix it so their first visible content exists when `Frame.Navigate` returns, matching the pages that do animate. Write the cause and the fix in the report.
- [ ] **Step 6: Headshot.**
  - Create `Headshot`, replace every `PersonPicture` + `Headshots.PlayerId` use with it at the same sizes, and delete `Headshots.cs`.
  - Fade the photo in over 150 ms only when it was downloaded, as `TeamLogo` does.
- [ ] **Step 7: Build and run the full suite.** Expected: 0 warnings, and all tests pass.
- [ ] **Step 8: Commit** "Consistent page transitions; Headshot control with no initials behind photos".

### Task 5: Spacing, Card and card grid

**Files:**
- Create: `src/Pivot.Core/Layout/CardGridMath.cs`, `src/Pivot.App/Controls/Card.cs` (a templated control) with its style in `src/Pivot.App/Themes/Generic.xaml` (create the file if it's missing, and merge it in `App.xaml`), and `src/Pivot.App/Controls/CardGridLayout.cs`
- Test: `tests/Pivot.Core.Tests/CardGridMathTests.cs`
- Modify: `src/Pivot.App/App.xaml` (spacing resources), `src/Pivot.App/Views/TeamsPage.xaml(.cs)`

**Interfaces:**
- Produces:
  - `public readonly record struct CardGrid(int Columns, double CardWidth)`
  - `public static CardGrid CardGridMath.Fit(double available, double minWidth = 320, double maxWidth = 440, double spacing = 12)`, using the Global Constraints formula. When `available` is ≤ 0 or NaN, it gives `(1, minWidth)`.
  - `Card : ContentControl`:
    - `bool IsClickable` (default false);
    - `event RoutedEventHandler Click`, raised on a left click, or on Enter or Space when focused, only when `IsClickable`;
    - visual states `Normal`, `PointerOver` and `Pressed`, used only when clickable, with the colours from Global Constraints;
    - `IsTabStop` set to `IsClickable`;
    - an automation peer of control type `Button` when clickable, and `Group` otherwise, with its name taken from `AutomationProperties.Name`.
  - `CardGridLayout : NonVirtualizingLayout`, for `ItemsRepeater`. It uses `CardGridMath.Fit` with dependency properties `MinItemWidth`, `MaxItemWidth` and `Spacing`. Each row is as tall as its tallest card.

- [ ] **Step 1: Write the failing tests** in `CardGridMathTests`:
  - 320 → (1, 320);
  - 651 → (1, 440): two columns need 652;
  - 652 → (2, 320);
  - 1000 → (3, (1000−24)/3);
  - 2000 → (6, (2000−60)/6): the column count comes from the 320 minimum, so each card stays near it;
  - 0 → (1, 320);
  - NaN → (1, 320).
- [ ] **Step 2: Run them.** Expected: FAIL to compile.
- [ ] **Step 3: Implement `CardGridMath`, then run.** Expected: PASS.
- [ ] **Step 4: Implement `Card`, `CardGridLayout`, and the `Space*` resources.**
- [ ] **Step 5: Prove it on Teams.**
  - Switch `TeamsPage`'s team tiles to an `ItemsRepeater` with `CardGridLayout`, each tile a clickable `Card` holding the team logo (48), the name and the record.
  - Remove that page's `PageColumn`.
  - Keep the existing click navigation and accessible names.
- [ ] **Step 6: Build and run the full suite.** Expected: 0 warnings, and all tests pass.
- [ ] **Step 7: Commit** "Spacing scale, Card control and card grid; Teams uses them".

### Task 6: Acrylic team surface

**Files:**
- Create: `src/Pivot.Core/Teams/TeamSurface.cs`, `src/Pivot.App/Controls/TeamSurfaceLayer.cs`
- Test: `tests/Pivot.Core.Tests/TeamSurfaceTests.cs`
- Modify: `src/Pivot.App/Views/TeamPage.xaml(.cs)`, `src/Pivot.App/Views/GamePage.xaml(.cs)`
- Delete: `src/Pivot.App/Controls/TeamWashLayer.cs`. Also delete `TeamWash`'s `ForTeam`/`ForGame`/`Alpha` and their tests once they're unused. Keep `Blend` and the background constants if `TeamSurface` uses them, or move them.

**Interfaces:**
- Consumes: `TeamColors.Visible`, `TeamColors.ForGame`, `TeamColors.Contrast`, `Rgb`.
- Produces:
  - `public sealed record SurfaceSpec(IReadOnlyList<WashStop> Stops, IReadOnlyList<Rgb> Fallbacks, Rgb Tint, double TintOpacity)`
  - `TeamSurface.ForTeam(int teamId, string season, bool dark)`: diagonal from the top-left, with stops at 0 (the alpha) and 0.7 (zero), and one fallback.
  - `TeamSurface.ForGame(int homeId, int awayId, string season, bool dark)`:
    - the away colour at offset 0, fading to zero at 0.5;
    - the home colour from 0.5 at zero, rising to the alpha at 1;
    - two fallbacks, away first.
  - `TeamSurface.EffectiveAlpha(Rgb colour, bool dark)`: the start of 0.45, lowered by 0.01 until the contrast rule in Global Constraints holds.
  - `TeamSurface.TintOpacity = 0.55`.
  - `TeamSurfaceLayer : Grid`, a drop-in for `TeamWashLayer`, with the same `ShowTeam`/`ShowGame`/`Clear` calls the pages use today.
    - It draws a `LinearGradientBrush` from `Stops`, with an in-app `AcrylicBrush` layer on top: `TintColor`=`Tint`, `TintOpacity`=0.55, `FallbackColor`=the first fallback. For a game there are two half-width acrylic layers, so each half falls back to its own colour.
    - It redraws on theme and transparency changes, as `TeamWashLayer` does.

- [ ] **Step 1: Write the failing tests:**
  - `Every_team_surface_passes_contrast_in_both_themes`: all 30 current teams plus Seattle (`1610612760` in `2005-06`), dark and light. `Contrast(text, Blend(stop colour, alpha × 0.45, base))` is ≥ 4.5 for every stop and every fallback.
  - `Fallback_is_the_effective_blend`
  - `Game_surface_has_two_fallbacks_away_first`
  - `Alpha_never_exceeds_start`: ≤ 0.45.
  - `Light_colour_lowers_alpha`: a light primary in the light theme gets an alpha below 0.45.
- [ ] **Step 2: Run them.** Expected: FAIL to compile.
- [ ] **Step 3: Implement `TeamSurface`, then run.** Expected: PASS.
- [ ] **Step 4: Replace `TeamWashLayer` with `TeamSurfaceLayer`** on Team and Game pages, keeping the current placement, the negative margin, and the same-team reload behaviour.
- [ ] **Step 5: Delete the dead wash code and its tests.**
- [ ] **Step 6: Build and run the full suite.** Expected: 0 warnings, and all tests pass.
- [ ] **Step 7: Commit** "Acrylic team surface replaces the banding gradient wash".

## Notes on choices

- **`PageColumn` stays until each page is redone.**
  - The design retires the width cap. Removing it now, before Plans 8 and 9 redo the pages, would stretch today's thin rows even wider, which is the over-spreading the design forbids.
  - So Plan 7 removes it only on Teams, the page it rebuilds as the card-grid proof. Plans 8 and 9 remove it page by page.
- **No grain-texture fallback yet.**
  - The design lets cards use a grain texture if in-app acrylic is too slow on a grid of 15 or more cards.
  - Plan 7 has no such grid of team surfaces (Teams cards carry no surface), so the measurement and any texture belong in Plan 8, where game cards exist.
  - Headers use acrylic as decided.
- **Fallbacks are solid colours,** as the design says. A solid colour can't band. A game uses two half-width solids.
- **Logos warm in memory for the current season only.** That is about 30 decodes once per session, which covers the logos seen most. Other seasons fill the cache on first view.
- **Recent searches store display text,** so the list shows instantly without querying, and a stale item still reads sensibly. Opening it goes through the normal page, which handles not-found.
- **Table and W/L chip styles** move to Plan 9, which is the first plan to use them.
