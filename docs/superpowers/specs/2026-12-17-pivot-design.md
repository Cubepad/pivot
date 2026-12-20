# Pivot — Design

*Native Windows (WinUI 3) NBA stats app. Design date: 2026-12-17.*

## 1. Intent

Pivot is a personal desktop app for exploring NBA stats: comparing players, looking at team records, and going back through past games.

Free sites (SofaScore, Basketball Reference, NBA.com) already have the data, but their layouts make these jobs harder than they should be. Pivot's identity is **the best-designed way to explore NBA stats**. It competes on design, speed and how easy comparisons are, not on having more numbers or live scores.

The app is built mainly for the owner's own use, and for weekly use: checking players, teams and recent games.

## 2. Goals, non-goals, anti-goals

**Goals**
- Compare any players in three modes (season, head-to-head, career) on one screen.
- A game page for any past game: box score plus a game-flow (lead margin) graph.
- Team pages with record, season trend, splits, schedule/results and roster.
- League standings.
- Every season from 1996–97 to now.
- Fast: pages open instantly from local data, and the app works offline for anything already synced.

**Non-goals (for now)**
- Live scores during games. The free live feeds exist and could be added later, but they're not part of this design.
- Seasons before 1996–97.
- Mobile, web, accounts or cloud sync.
- Publishing to the Microsoft Store (possible later, but nothing is designed around it).

**Anti-goals (it fails if…)**
- It looks and feels like a spreadsheet, like the sites it's meant to replace.
- Pages wait on the network for things that should be local (comparisons, splits, records).
- It hammers NBA.com hard enough to get blocked.

## 3. Constraints

- **Data source:** NBA.com's public stats endpoints (stats.nba.com), as documented by the open-source `nba_api` project. They're unofficial and undocumented, can change without notice, and are covered by NBA.com's terms of use. That's acceptable for a personal app, but the data layer must be easy to fix when an endpoint changes.
- NBA.com tends to reject requests without browser-like headers. Copy the headers `nba_api` sends.
- Requests must be paced (roughly one at a time with a short delay between them) and retried with backoff on failure.
- Everything must be free: no paid APIs and no server.
- Windows 10/11 desktop, WinUI 3 (Windows App SDK), C#.

## 4. Approaches considered

| | Approach | Trade-off |
|---|---|---|
| A | Sync everything locally, including all play-by-play | Fastest app and fully offline, but the first sync is tens of millions of plays: many hours, several GB, and a high risk of being blocked. |
| B | Fetch each page on demand, then cache it | Simplest to build, but career comparisons and splits need hundreds of games, so pages are slow the first time. No offline use, and many more requests. |
| **C** | **Hybrid (chosen)** | Sync the light summary data for all seasons, and fetch play-by-play only when a game's page is first opened, then keep it forever. Comparisons and splits are instant, the first sync is manageable, and the only wait is a second or two the first time you open an old game. |

**Chosen: C.**

## 5. Data design (decided)

**Synced for every season since 1996–97 (regular season and playoffs):**
- Teams (including historical names and relocations) and players (bio, position, height, birth date for age-based career comparisons).
- Season schedules and results.
- Player game logs: every player's stat line for every game. This is the base for comparisons, head-to-head and splits.
- Team game logs.
- Full box scores per game, including starters vs bench and +/-.
- Standings.

**Fetched on demand, then cached forever:**
- Play-by-play for a single game, fetched when its game page is first opened. It provides the score after every play, which is what draws the game-flow graph. Past games never change, so they never need fetching again.

**Updates:**
- A nightly (or on-launch) update fetches only games completed since the last sync, plus refreshed standings and the current season's rosters.

**Storage:**
- A local SQLite database (`Microsoft.Data.Sqlite`). Derived values such as splits, rankings among the 30 teams and run detection are calculated locally from the stored games.

**First run:**
- The app opens immediately on whatever has synced so far, starting with the current season. Older seasons fill in from newest to oldest in the background, with visible progress.

## 6. What the user sees (decided)

**Compare** (the main feature, one click from anywhere)
- Any player name or card has a "Compare" action.
- Up to 4 players.
- Mode switcher with the same players kept across modes:
  - **This season:** per-game, per-36 and advanced stats side by side, plus a last-10-games trend chart.
  - **Head-to-head:** only the games where the players faced each other, with averages in those games and a clickable list of the games.
  - **Career:** career totals and averages, plus a season-by-season chart with careers overlaid **by age**.
- Comparisons can be saved and update automatically as new games sync. The last-used mode is remembered.

```
 [ Player A ▾ ]  vs  [ Player B ▾ ]  [+ add up to 4]
 ( This season | Head-to-head | Career )
 Per game | Per 36 | Totals
 PTS   ████████████ 31.4   ███████████ 29.8
 ...
 [ Last 10 games trend ]
```

**Game page**
- Header with the final score, date and teams.
- **Game-flow graph:** score margin across the game, filled in each team's colour above and below zero, with quarter markers. Hovering shows the score and game clock at that point.
- Below the graph: largest lead, number of lead changes and times tied. Scoring runs are marked on the graph (for example "DAL 12–0 run").
- **Box score:** both teams, starters and bench, and the standard columns including +/-. Clicking a player opens their page or adds them to a comparison.

**Team page**
- Tabs: Overview | Schedule & results | Splits | Roster.
- **Overview:** record, conference rank, streak, and a "season so far" chart of win percentage over time. Team stats (offence, defence, pace) show both the value and the team's rank out of 30.
- **Schedule & results:** every game with its score and a tiny game-flow sparkline (drawn once that game's play-by-play has been fetched), linking to the game page.
- **Splits:** home and away, against teams above and below .500, in close games (decided by 5 or fewer points), on back-to-backs, and by month.
- **Roster:** players with their season stats and a Compare action on each.
- **Team vs team compare**, including their games against each other this season.

**Standings**
- Conference and league tables, sortable by any column, with a season picker.

**Player page** (implied by the above)
- Bio, current season stats, career table by season, and game log, with a Compare action.

**Home** *(my call)*
- The latest results (last night's games, each with its sparkline), saved comparisons, and a quick standings snapshot.

**Navigation**
- Left-hand navigation: Home, Compare, Teams, Standings, Games, Saved, plus a global search box for players, teams and games.

## 7. Tech (decided)

- WinUI 3 / Windows App SDK, C#, MVVM with `CommunityToolkit.Mvvm`.
- Local SQLite via `Microsoft.Data.Sqlite`.
- `HttpClient` calling the NBA.com stats endpoints directly, using `nba_api`'s documentation as the map of endpoints and parameters. No Python.
- Charts with LiveCharts2 and/or Win2D. The game-flow graph and sparklines are likely custom Win2D drawing.

## 8. Left to the builder

- Exactly which NBA.com endpoints to use for each dataset (for example league-wide game log endpoints versus per-game box score endpoints), and the database schema.
- Request pacing values, retry policy, and how sync progress and errors are shown.
- Which advanced stats appear by default in "This season" compare (a sensible standard set, such as TS%, usage and assists-to-turnovers).
- The scoring-run threshold (for example a 10–0 run or bigger).
- Where the sparkline appears when a game's play-by-play hasn't been fetched yet (blank or a placeholder), and whether to pre-fetch play-by-play for recent games during the nightly update.
- Visual design: colours, typography and team colour palettes, consistent with Fluent and WinUI 3.
- How to handle franchises that moved or were renamed (for example the Seattle SuperSonics becoming the Oklahoma City Thunder) in team history views.

## 9. Roadmap

| Plan | Covers | Status |
|---|---|---|
| 1 | Foundation: navigation shell, NBA.com client, local database, background sync, Standings | Done (2026-12-18) |
| 2 | Players and Compare: three modes, up to 4 players, saved comparisons, player page, player search | Done (2026-12-19) |
| 3 | Game pages: box score, play-by-play on demand, game-flow graph, Games by date | Done (2026-12-20) |
| 4 | Team pages: overview, schedule and sparklines, splits, roster, team vs team | Planned: `plans/2026-12-20-pivot-team-pages.md` |
| 5 | Home, global search (teams and games), visual polish, **team logos and player headshots** | Not planned yet |

**Team logos and player headshots (added 2026-12-18, owner's request).** Show team logos in Standings, team pages, game pages and Compare, and player headshots on player chips, the player page and search results. Images come from NBA.com's public image CDN, keyed by the `TEAM_ID` and `PLAYER_ID` already stored. Each one is downloaded the first time it's shown, through the same paced client rules, then cached on disk so it works offline. Show initials or the abbreviation until an image arrives, and when none exists. Plan 2 already uses `PersonPicture` for players, so headshots can be added there without layout changes. Planned for Plan 5, or earlier if a plan touches those screens anyway.
