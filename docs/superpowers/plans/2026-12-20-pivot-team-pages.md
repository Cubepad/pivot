# Pivot — Plan 4: Team pages

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every team and season since 1996-97 gets a team page with Overview, Schedule & results, Splits and Roster tabs. A Teams screen lists the teams, and a team vs team compare shows two teams side by side with their games against each other.

**Architecture:** Builds on Plans 1–3.
- **Local data only:** everything comes from tables that sync already fills (`games`, `team_game_lines`, `player_game_lines`, `team_seasons`, `standings`) plus Plan 3's cached game flows. No new NBA.com calls and no schema change.
- **Calculations in Core:** team ratings, ranks, splits, streaks and the win-percentage trend are pure, tested code in `Pivot.Core`.
- **Off the UI thread:** a team page reads a whole season, so its view model loads on the thread pool with its own `PivotDb` and applies results through `dispatch`.
- **Reuse:** the trend chart is Plan 2's `LineChart`; schedule sparklines are Plan 3's `Sparkline`; Compare actions use `CompareViewModel.AddPlayer`.

**Tech Stack:** C# / .NET 10, WinUI 3 (Windows App SDK 2.7.2), CommunityToolkit.Mvvm 8.4.2, Microsoft.Data.Sqlite, xUnit. Nothing new.

**Spec:** `docs/superpowers/specs/2026-12-17-pivot-design.md` (§6 Team page and Navigation, §8 franchise moves).

**Later plans (not in this one):** Plan 5 adds Home, global search for teams and games, visual polish, and team logos and player headshots.

## Running things

- `dotnet`: use `"C:\Program Files\dotnet\dotnet.exe"` and set `DOTNET_CLI_TELEMETRY_OPTOUT=1`.
- Tests: `dotnet test tests/Pivot.Core.Tests --filter <ClassName>`, then the full suite before each commit.
- App build: `dotnet build src/Pivot.App -p:Platform=x64` must stay at **0 warnings**.

## Global Constraints

- **Seasons:** "Regular Season" games drive the record, streak, trend, team stats, ranks, splits and roster. Playoff games appear in the schedule, labelled "Playoffs", and in head-to-head lists.
- **Final games only count:** a game whose `home_pts` or `away_pts` is null is shown in the schedule as "Not final" and is left out of every number.
- **Team stats** (per game unless noted), each with its rank among the teams that played that season ("3rd of 30"; 29 teams before 2004-05):
  - PTS, OPP PTS, REB, AST, TOV, FG%, 3P%, FT%, eFG%.
  - **Possessions** per team game = FGA − OREB + TOV + 0.44 × FTA. A game's possessions = the average of the two teams' estimates.
  - **ORtg** = 100 × points ÷ possessions, **DRtg** = 100 × opponent points ÷ possessions, **Net** = ORtg − DRtg, all over the season's totals.
  - **Pace** = 48 × possessions ÷ (team minutes ÷ 5), where team minutes = the sum of the team's player minutes in that game, or 240 when the game has no player lines.
  - Lower is better for OPP PTS, TOV and DRtg; higher is better for the rest. Ties share a rank ("T-4th").
- **Splits** (Regular Season, final games), each showing W–L, win %, PTS, OPP PTS and Net:
  - Home / Away.
  - vs .500 or better / vs under .500, using each opponent's win % over that season's final Regular Season games.
  - Close games: final margin of **5 or fewer** points (overtime included) / all other games.
  - Back-to-back: the second game of two on consecutive days (any season type counts as the first game) / rested games.
  - By month, in season order (Oct, Nov, … ; only months with games).
- **Streak:** "W3" or "L2" from the team's latest final Regular Season games; "—" without any.
- **Conference rank** comes from `standings` for that season; "—" when missing.
- **Franchise names:** each season shows the city and name from `team_seasons` for that season (Seattle SuperSonics through 2007-08, Oklahoma City Thunder after). The franchise is always keyed by `team_id`.
- **Team colour accent:** the team's primary, or its secondary if the primary has contrast below 1.5:1 against the page background (#FBFBFB light, #202020 dark), using Plan 3's `TeamColors`.
- Views never read SQLite on the UI thread for season-sized queries. A `PivotDb` is never shared across threads. VM state changes only through `dispatch`; a newer load makes older results be ignored.
- Free only, no new NuGet packages, no new NBA.com requests.

## Review Focus

1. **Relocated or renamed franchises:** a 2005-06 page for team 1610612760 says "Seattle SuperSonics" in the header, roster and schedule, and its overview lists the franchise history ("Seattle SuperSonics 1996-97 – 2007-08 · Oklahoma City Thunder 2008-09 – 2025-26"). New Orleans and Charlotte name changes come out the same way, from the data. *(Tasks 1, 4.)*
2. **Seasons with few, no or unusual games:**
   - The current season early on, a season not synced yet, the 66-game 2011-12 and 72-game 2020-21 seasons, and the 2019-20 season that stopped mid-way.
   - No division by zero anywhere (a split with no games shows "—").
   - Ranks use the number of teams that actually played (29 before 2004-05).
   - A season with no games for this team shows "No games for this team in {season}".
   *(Tasks 2, 3, 4.)*
3. **Not-final games** (today's games) appear in the schedule as "Not final" and are excluded from the record, streak, stats, ranks, splits and roster. *(Tasks 1, 2, 3.)*
4. **Traded players:** the roster shows only a player's games for this team, and a player who played for two teams appears on both rosters with each team's numbers. *(Task 1.)*
5. **Exactly .500 opponents and edge splits:** an opponent at exactly .500 counts as ".500 or better"; a team's first game of the season is never a back-to-back; a Regular Season game the day after a play-in or other game still counts as a back-to-back. *(Task 3.)*

---

### Task 1: Team season queries

**Files:**
- Modify: `src/Pivot.Core/Data/PivotDb.cs`, `src/Pivot.Core/Data/Records.cs`.
- Test: `tests/Pivot.Core.Tests/TeamQueryTests.cs`.

**Interfaces:**
- Consumes: Plan 1 tables and indexes (`ix_team_game_lines_team`, `ix_games_season_date`), Plan 3's `GetFlowJson`.
- Produces records:
  - `TeamGameRow(string GameId, string Season, string SeasonType, DateOnly Date, bool IsHome, int OppTeamId, string OppAbbr, int? Pts, int? OppPts, TeamGameLine? Line, TeamGameLine? OppLine, double TeamMinutes)`. Pts/OppPts null when not final. `TeamMinutes` is the sum of the team's player minutes, or 240 when there are none.
  - `RosterLine(int PlayerId, string Name, int Games, double Min, int Pts, int Reb, int Ast, int Stl, int Blk, int Tov, int Fgm, int Fga, int Fg3m, int Fg3a, int Ftm, int Fta, int PlusMinus)`: season totals for one player with one team.
  - `FranchiseSpan(string City, string Name, string Abbreviation, string FirstSeason, string LastSeason)`.
- Produces `PivotDb` methods:
  - `IReadOnlyList<TeamGameRow> GetTeamGames(int teamId, string season)`: all season types, ordered by date then game_id. Opponent abbreviation from `team_seasons` for that season, falling back to the id as text.
  - `IReadOnlyList<TeamGameRow> GetSeasonTeamGames(string season, string seasonType)`: every team's games for the season (two rows per game), for ranks and opponent win %.
  - `IReadOnlyList<RosterLine> GetRoster(int teamId, string season)`: Regular Season, final games only, ordered by total minutes desc. Names fall back to the id as text.
  - `IReadOnlyList<FranchiseSpan> GetFranchiseHistory(int teamId)`: consecutive seasons with the same city and name merged into one span, oldest first.
  - `IReadOnlyList<string> GetTeamSeasons(int teamId)`: seasons with at least one game for the team, newest first.
  - `IReadOnlyList<TeamSeason> GetTeamsInSeason(string season)`: teams with games that season, ordered by city then name.
  - `IReadOnlyDictionary<string, string> GetFlowJsons(IReadOnlyCollection<string> gameIds)`: cached flows for those games in one query (chunked at 500 ids).

- [ ] **Step 1: Write the failing tests:**
  - `Team_games_include_opponent_and_both_lines`
  - `Not_final_game_has_null_points` *(Review Focus 3)*
  - `Team_minutes_sum_players_or_default_240`
  - `Roster_counts_only_games_for_this_team` *(Review Focus 4)*: a player traded mid-season appears on both teams' rosters with each team's totals.
  - `Roster_skips_playoffs_and_not_final`
  - `Franchise_history_merges_seasons_and_splits_on_rename` *(Review Focus 1)*: Seattle 1996-97..2007-08 then Oklahoma City 2008-09..2009-10.
  - `Team_seasons_newest_first_and_teams_in_season`
  - `Flow_jsons_batch_returns_only_cached`
- [ ] **Step 2:** Run `--filter TeamQueryTests`. Expected: FAIL.
- [ ] **Step 3: Implement.** Parameterised SQL in the existing style. `GetSeasonTeamGames` must be one query (join `games` to both teams' `team_game_lines` and a grouped `player_game_lines` minutes subquery), not one per team.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Team season queries"`.

### Task 2: Team season stats and ranks

**Files:**
- Create: `src/Pivot.Core/Teams/TeamStats.cs`.
- Modify: `src/Pivot.Core/Teams/TeamColors.cs` (add `Visible`).
- Test: `tests/Pivot.Core.Tests/TeamStatsTests.cs`.

**Interfaces:**
- Consumes: `TeamGameRow` (Task 1), `TeamColors` (Plan 3).
- Produces:
  - `record TeamRecord(int Wins, int Losses, double? WinPct, string Streak, string Home, string Away, string LastTen)`. Home/Away/LastTen read like "28-13".
  - `static TeamRecord TeamStats.Record(IReadOnlyList<TeamGameRow> games)`: Regular Season final games only.
  - `static IReadOnlyList<(double X, double Y)> TeamStats.WinPctTrend(IReadOnlyList<TeamGameRow> games)`: X = game number 1..n, Y = win % after that game (0..1).
  - `record StatValue(string Key, double? Value, int? Rank, int Of)`. Keys: `pts`, `opp_pts`, `reb`, `ast`, `tov`, `fg_pct`, `fg3_pct`, `ft_pct`, `efg_pct`, `ortg`, `drtg`, `net`, `pace`.
  - `static IReadOnlyDictionary<int, IReadOnlyList<StatValue>> TeamStats.SeasonTable(IReadOnlyList<TeamGameRow> seasonGames)`: every team's stats and ranks for one season, from `GetSeasonTeamGames`.
  - `static string TeamStats.RankText(int? rank, bool tied, int of)` like "3rd of 30" or "T-4th of 30"; "—" when rank is null. (`StatValue` may carry a `Tied` flag instead; pick one and use it in Task 4.)
  - `static Rgb TeamColors.Visible(int teamId, string season, Rgb background)`: primary unless its contrast is below 1.5, then secondary.

- [ ] **Step 1: Write the failing tests:**
  - `Record_counts_final_regular_season_games_only` *(Review Focus 3)*
  - `Streak_reads_latest_run`, and `Streak_is_dash_without_games`
  - `Win_pct_trend_steps_per_game`
  - `Possessions_ratings_and_pace_match_hand_calculation` (one small season worked out by hand in the test)
  - `Lower_is_better_for_drtg_tov_and_opp_pts`
  - `Ties_share_a_rank`
  - `Rank_is_out_of_teams_that_played` *(Review Focus 2)*: 29 teams → "of 29".
  - `Empty_season_gives_null_values_not_nan` *(Review Focus 2)*
  - `Visible_switches_black_on_dark`
- [ ] **Step 2:** Run `--filter TeamStatsTests`. Expected: FAIL.
- [ ] **Step 3: Implement.** Use the formulas in Global Constraints exactly; percentages are fractions (0..1) like Plan 2's `StatFormat` expects.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Team season stats, ranks and record"`.

### Task 3: Splits

**Files:**
- Create: `src/Pivot.Core/Teams/TeamSplits.cs`.
- Test: `tests/Pivot.Core.Tests/TeamSplitsTests.cs`.

**Interfaces:**
- Consumes: `TeamGameRow` (Task 1).
- Produces:
  - `record SplitRow(string Group, string Label, int Wins, int Losses, double? WinPct, double? Pts, double? OppPts, double? Net)`. Net here is points per game minus opponent points per game.
  - `static IReadOnlyList<SplitRow> TeamSplits.Compute(IReadOnlyList<TeamGameRow> teamGames, IReadOnlyList<TeamGameRow> seasonGames)`. Groups and labels, in this order:
    - "Location": "Home", "Away"
    - "Opponent": "vs .500 or better", "vs under .500"
    - "Margin": "Close (5 or fewer)", "Other"
    - "Rest": "Back-to-back", "Rested"
    - "Month": "October", "November", … only months with games, in season order.
  - Every group's rows always appear (except Month), with "—"-able nulls when empty.

- [ ] **Step 1: Write the failing tests:**
  - `Home_and_away_split`
  - `Exactly_500_opponent_counts_as_500_or_better` *(Review Focus 5)*
  - `Close_games_include_overtime_by_final_margin`
  - `Back_to_back_is_second_of_consecutive_days_and_counts_a_playoff_first_game` *(Review Focus 5)*
  - `Months_in_season_order_skip_empty`
  - `Empty_split_has_null_values` *(Review Focus 2)*
  - `Not_final_and_playoff_games_excluded` *(Review Focus 3)*
- [ ] **Step 2:** Run `--filter TeamSplitsTests`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Team splits"`.

### Task 4: Team, Teams and Team compare view models

**Files:**
- Create: `src/Pivot.Core/ViewModels/TeamViewModel.cs`, `TeamsViewModel.cs`, `TeamCompareViewModel.cs`, `src/Pivot.Core/Teams/TeamRefs.cs`.
- Test: `tests/Pivot.Core.Tests/TeamViewModelTests.cs`, `TeamsViewModelTests.cs`, `TeamCompareViewModelTests.cs`.

**Interfaces:**
- Consumes: Tasks 1–3, `GameFlowJson`/`GameAnalysis.Sparkline` (Plan 3), `StatFormat` (Plan 2), `Seasons` (Plan 1).
- Navigation parameters (in `TeamRefs.cs`): `record TeamRef(int TeamId, string? Season)` (null season = the team's latest season) and `record TeamPair(int TeamA, int TeamB, string Season)`.

**`TeamViewModel`:**
- Declaration: `partial class TeamViewModel : ObservableObject`, ctor `(Func<PivotDb> openDb, Action<Action>? dispatch = null)`.
- Members:
  - `void Load(TeamRef team)` and `void SelectSeason(string season)`; `Task? LastLoad` for tests.
  - `bool Loading`, `bool NotFound`, `string? Message` ("No games for this team in {season}").
  - `int TeamId`, `string Season`, `IReadOnlyList<string> SeasonOptions`.
  - Header: `string Title` ("Seattle SuperSonics"), `string Abbr`, `string RecordText` ("52-30 · 3rd in West · W4"), `IReadOnlyList<FranchiseSpan> History`.
  - Overview: `TeamRecord? Record`, `IReadOnlyList<(double X, double Y)> Trend`, `IReadOnlyList<TeamStatRow> Stats` where `record TeamStatRow(string Key, string Label, string Value, string Rank)`.
  - Schedule: `IReadOnlyList<ScheduleItem> Schedule` where `record ScheduleItem(string GameId, DateOnly Date, string SeasonType, bool IsHome, int OppTeamId, string OppAbbr, string Result, string Score, IReadOnlyList<SparkPoint>? Sparkline, int HomeTeamId, int AwayTeamId)`. Result is "W", "L" or "Not final"; Score reads like "112-108" (team first).
  - Splits: `IReadOnlyList<SplitRow> Splits`.
  - Roster: `IReadOnlyList<RosterRow> Roster` where `record RosterRow(int PlayerId, string Name, int Games, string Min, string Pts, string Reb, string Ast, string FgPct, string Fg3Pct, string PlusMinus)` (per game, formatted).
  - Other teams that season for "Compare with…": `IReadOnlyList<TeamSeason> OtherTeams`.
- Load behaviour: sets `Loading`, runs all reads and calculations in `Task.Run` with its own `PivotDb`, then applies every property in one `dispatch`. A newer `Load`/`SelectSeason` makes older results be ignored. An unknown team id (no seasons) sets `NotFound`. Exceptions end as `Message` = "Couldn't load this team", never thrown.

**`TeamsViewModel`:**
- Ctor `(Func<PivotDb> openDb, Func<DateOnly> today, Action<Action>? dispatch = null)`; `void Load()`.
- `IReadOnlyList<TeamGroup> Groups` where `record TeamGroup(string Conference, IReadOnlyList<TeamListItem> Teams)` and `record TeamListItem(int TeamId, string Name, string Abbr, string RecordText)`. Conferences "East", "West" from that season's standings; teams without a standings row go in a group "Teams". Season = `Seasons.Current(today())`, or the latest season with games if the current one has none.

**`TeamCompareViewModel`:**
- Ctor `(Func<PivotDb> openDb, Action<Action>? dispatch = null)`; `void Load(TeamPair pair)`.
- `string TitleA`, `string TitleB`, `IReadOnlyList<TeamCompareRow> Rows` where `record TeamCompareRow(string Label, string ValueA, string RankA, string ValueB, string RankB, int Better)` (Better: −1 A, +1 B, 0 tie or missing).
- `IReadOnlyList<Series> Trend` (two series, Plan 2's `Series` with the team id in `PlayerId`).
- `IReadOnlyList<HeadToHeadItem> Games` where `record HeadToHeadItem(string GameId, DateOnly Date, string SeasonType, string Matchup, string Score)`; `string HeadToHeadText` like "Series 2-1 BOS" (Regular Season and Playoffs listed, record counts both).
- Same loading, staleness and error rules as `TeamViewModel`.

- [ ] **Step 1: Write the failing tests:**
  - `Loads_header_record_and_stats_off_the_ui_thread`
  - `Seattle_season_uses_supersonics_name_and_history` *(Review Focus 1)*
  - `Season_without_games_shows_message` *(Review Focus 2)*
  - `Unknown_team_is_not_found`
  - `Schedule_marks_not_final_and_playoffs_and_uses_cached_sparklines` *(Review Focus 3)*
  - `Newer_load_wins_over_stale_result`
  - `Teams_grouped_by_conference_with_records`
  - `Compare_marks_better_value_respecting_lower_is_better`
  - `Compare_lists_head_to_head_games_and_series_text`
- [ ] **Step 2:** Run `--filter "TeamViewModelTests|TeamsViewModelTests|TeamCompareViewModelTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit: `"Team, Teams and Team compare view models"`.

### Task 5: Team page

**Files:**
- Create: `src/Pivot.App/Views/TeamPage.xaml(.cs)`, `src/Pivot.App/Controls/TeamBrushes.cs` (add `Visible`, which wraps `TeamColors.Visible` with the theme background).
- Modify: `src/Pivot.App/Navigator.cs` (tag "Team" takes a `TeamRef`), `src/Pivot.App/AppServices.cs` (register `TeamViewModel` transient with the UI dispatcher).
- Consumes: Task 4, `LineChart` (Plan 2), `Sparkline` (Plan 3), `CompareViewModel.AddPlayer`.

- [ ] **Step 1: Header.** Team name in large type with a coloured accent bar (`TeamBrushes.Visible`, redrawn on theme change), the record line, a season `ComboBox` (`SeasonOptions`), and a "Compare with…" `ComboBox` of `OtherTeams` that opens Team compare. A `ProgressRing` while `Loading`; "Team not found" or the `Message` centred when set.
- [ ] **Step 2: Tabs** with a `SelectorBar` (or `Pivot`): Overview | Schedule & results | Splits | Roster.
  - **Overview:** record card (W-L, win %, home, away, last 10, streak), the trend `LineChart` (x "Game", y "Win %"), the stats table (Stat, Value, Rank), and the franchise history line when it has more than one span.
  - **Schedule & results:** one row per game: date, "vs"/"@" and opponent, result, score, a "Playoffs" tag for playoff games, and a `Sparkline` (80×24). Rows click through to the Game page.
  - **Splits:** one table, grouped with small headings: Split, W-L, Win %, PTS, OPP, Net. Nulls show "—".
  - **Roster:** Player, GP, MIN, PTS, REB, AST, FG%, 3P%, +/−. Names open the Player page; a "+" button adds to Compare with the same feedback messages as the Game page ("Added {Name} to Compare" / "Compare already has 4 players" / "{Name} is already in Compare").
- [ ] **Step 3:** Numbers use tabular figures and right alignment; list rows override `ToString()` for screen readers (as Plan 3 did); icon-only buttons have `AutomationProperties.Name`.
- [ ] **Step 4:** Refresh the page after a sync while it is loaded (hook `ShellViewModel.SyncCompleted` on Loaded, unhook on Unloaded), keeping the selected season and tab.
- [ ] **Step 5:** Run the full suite and build the app. Expected: PASS, 0 warnings.
- [ ] **Step 6:** Commit: `"Team page"`.

### Task 6: Teams screen, Team compare page and links

**Files:**
- Create: `src/Pivot.App/Views/TeamsPage.xaml(.cs)`, `src/Pivot.App/Views/TeamComparePage.xaml(.cs)`.
- Modify: `Navigator.cs` (map "Teams" to `TeamsPage`; tag "TeamCompare" takes a `TeamPair`), `AppServices.cs`, `StandingsPage` (team names link to the Team page for that season), `GamePage` (team names in the header and box score headings link to the Team page for the game's season).
- Consumes: Tasks 4–5.

- [ ] **Step 1: Teams screen.** Two columns (East, West, or one "Teams" group) of buttons: team name, abbreviation and record, with the team's accent colour as a left bar. Clicking opens the Team page for the current season. Empty state: "No teams synced yet".
- [ ] **Step 2: Team compare page.** Header "{TitleA} vs {TitleB} · {Season}"; the stats table with both values and ranks, the better value in bold (and an accessible "better" note, not colour alone); the two-team trend `LineChart`; the head-to-head games list with the series text, rows linking to the Game page. Each title links to that team's page. A `ProgressRing` while loading; error text when the VM reports one.
- [ ] **Step 3: Links.** Standings team names and Game page team names navigate with `Navigator.Go("Team", new TeamRef(id, season))`. Keep existing Standings sorting and Game page layout unchanged otherwise.
- [ ] **Step 4:** Run the full suite and build the app. Expected: PASS, 0 warnings.
- [ ] **Step 5: F5 checklist for the human:**
  - Teams shows East and West with records; click a team.
  - Overview: record, conference rank, streak, the trend chart, and stats with "nth of 30".
  - Schedule: every game with scores, playoff tags, sparklines for games you've opened; click one to open its game.
  - Splits: home/away, .500 opponents, close games, back-to-backs, months.
  - Roster: season averages; "+" adds to Compare; names open player pages.
  - Change to 2005-06 for Oklahoma City (1610612760): it says Seattle SuperSonics, with the franchise history.
  - Pick 2011-12 (66 games) and 1998-99 (50 games): nothing breaks and ranks say "of 29" for 1998-99.
  - Compare with another team: both columns, the better value in bold, and their games this season.
  - Standings and Game page team names open team pages.
- [ ] **Step 6:** Commit: `"Teams screen, team compare and links"`.

---

## Notes on choices

- **No new data.** Every number on the team pages comes from games already synced, so team pages work offline and add no load on NBA.com.
- **Ratings from box score totals.** Possessions use the standard estimate (FGA − OREB + TOV + 0.44 × FTA), averaged across both teams. NBA.com's own ratings use play-by-play possessions, so values can differ from NBA.com by about a point. Ranks are calculated the same way for every team, so they are consistent.
- **Franchise moves** (spec §8 left this open). A franchise is one `team_id`. Each season shows the name it had that season, and the overview lists the franchise's names over time. Teams pages show the current name.
- **Back-to-backs** count the second night only, which is the usual meaning of "on a back-to-back".
- **Rank out of the teams that played** rather than always 30, because 1996-97 to 2003-04 had 29 teams.
