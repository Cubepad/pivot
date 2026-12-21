# Plan 9: Team, Standings, Player and Compare Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Finish the UI redesign on the four pages Plan 8 didn't reach.

**Architecture:** Rules and data (last ten results, stat groups) go in `Pivot.Core` with tests; pages use the shared panels from the wide-layout work (`StatRowPanel`, `ResponsiveColumns`, `CardGridLayout`).

**Spec:** `docs/superpowers/specs/2026-12-21-pivot-ui-redesign-design.md`, section "Plan 9", and the wide-window rules in `2026-12-21-pivot-game-wide-layout-design.md`.

## Global Constraints

- W chips are green, L chips red, and every chip carries its letter.
- Last 10 is regular season only, oldest to newest left to right. The "7-3" record stays as the tooltip.
- Tables stretch with the window: no wide gap between a name and its numbers.
- The Player tab, log season and scroll position survive Back and Forward.

## Review Focus

- A team with fewer than ten games, or none: only the games played show; no games shows nothing.
- NBA Cup final and playoff games never count toward Last 10.
- A window too narrow for ten chips: the record text shows instead of clipped chips.
- A player with no games this season, and one with no bio: no empty cards.
- Compare with one player and with four; the add box when four are picked.

## Tasks

### Task 1: Last ten results and the Standings table
- [ ] Test, then add `PivotDb.GetLastResults(string season, int count) -> IReadOnlyDictionary<int, IReadOnlyList<bool>>` (true = win, oldest first).
- [ ] `StandingRowVm.Results` (`IReadOnlyList<bool>`), filled by `StandingsViewModel`; announced in the row's name as "last 10 7-3".
- [ ] `Controls/ResultChips`: chips when they fit, else the record; tooltip = record.
- [ ] Standings columns become proportional, rows 44 high with 24 px logos.

### Task 2: Team page
- [ ] Test, then add `TeamStatGroups.Group(stats)`: Scoring, Shooting, Rebounds and passing, Ratings; an unknown stat lands in the last group, so none disappears.
- [ ] Overview: record tiles across the top, then the win % chart beside a two-column grid of stat cards with a team-colour edge.
- [ ] Shorter header with the team's own surface; the chart loses its overlapping axis title.

### Task 3: Player tabs
- [ ] `SelectorBar` Overview / Career / Game log under the header; state gains the tab.
- [ ] Overview: season tiles, bio, and the last five games, so a wide window isn't empty.
- [ ] Career and Game log tables use `StatRowPanel` and fill the width.

### Task 4: Compare
- [ ] Chips and the add box share one row.
- [ ] Stat rows become a table: one equal column per player, headed by the name over that player's colour.

### Task 5: Verify
- [ ] Full test run, Debug and Release builds, each page checked on screen wide and narrow, roadmap row 9 marked done.
