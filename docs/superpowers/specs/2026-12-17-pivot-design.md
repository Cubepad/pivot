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
- Live box scores and play-by-play during games. Live scores were added later (row 17).
- Seasons before 1996–97 were left out at first; they are planned now (rows 26 to 29).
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
- **Schedule & results:** a month calendar with arrows between months. Each game sits on its day with the opponent, W or L and the score (or the tip-off time), opens the same hover preview as a game card, and links to the game page. The month's record and the record on each weekday are shown above it.
- **Splits:** home and away, against teams above and below .500, in close games (decided by 5 or fewer points), on back-to-backs, and by month.
- **Roster:** players with their season stats and a Compare action on each.
- **Team vs team compare**, including their games against each other this season.

**Standings**
- Conference and league tables, sortable by any column, with a season picker.

**Player page** (implied by the above)
- Bio, current season stats, career table by season, and game log, with a Compare action.

**Home** *(my call)*
- The latest results (last night's games, each with its sparkline), favourite teams and players, and a quick standings snapshot.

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
| 4 | Team pages: overview, schedule and sparklines, splits, roster, team vs team | Done (2026-12-20) |
| 5 | Shell, layout and stats: sync control, back/forward navigation, one page layout with two columns on wide windows, per-player Compare seasons, rTS% | Done (2026-12-20) |
| 6 | Home, global search (teams and games), **team logos and player headshots** (logos first), team colour washes, visual polish | Done (2026-12-21): `plans/2026-12-20-pivot-home-search-images.md` |
| 7 | UI redesign, app frame: Store-style title bar search with recents, fixed rail, sync status top right, page transitions, instant logos, Headshot control, Card / card grid / acrylic team surface (see `specs/2026-12-21-pivot-ui-redesign-design.md`) | Done (2026-12-21): `plans/2026-12-21-pivot-app-frame.md` |
| 8 | UI redesign: game cards with hover flow preview, Games and Home grids, favourite teams, Game page header and box score colours | Done |
| 8b | Game page tabs, large hover preview, wide layouts, game labels ([design](2026-12-21-pivot-game-wide-layout-design.md)) | Done |
| 9 | UI redesign: Team, Standings (Last 10 chips), Player tabs, Compare | Done |
| 10 | Polish: team schedule calendar, arenas (from the league schedules, 1996-97 on), preview that shrinks back into its card, Refresh icon that spins during a sync, small animations | Done |
| 11 | Advanced search: stat questions in plain words from the search bar, answered on their own page. A built-in reader turns the question into filters; words it can't place go to Windows' on-device model (Phi Silica on Copilot+ PCs), which may only add what the question supports. Saved: favourite teams, performances, games and comparisons. Store-style sidebar | Done |
| 12 | Sidebar measured against the Microsoft Store's. Settings page: theme, team colours, game previews, animations, start page, favourite teams, automatic updates while open, on-device AI, storage, shortcuts, reset | Done |
| 13 | Performance score: every game of 10 or more minutes scored from 1 to 10. Box score stats are weighed against that season's league averages, so eras compare fairly; 6.8 is a typical game and a poor one scores about 6, on the same scale as Sofascore's ratings (398 games compared: 0.25 apart on average, rank correlation 0.96). What is expected of a player hardly grows with minutes, and missed shots cost about half a possession, so carrying a team counts. For defense, a fifth of the player's plus-minus (up to 12 either way) and of the points the opponent was held under the league's rate count too, and blocks and steals weigh more; the weights were set by how well one season predicts the next one's margins and against 29 MVP votes. Standing out adds more: a player whose production (points, rebounds, assists, steals, blocks, turnovers) is over 15 points' worth ahead of their best teammate's gets 0.7 for each further point, up to 15 of them, and 40% of that after a loss. 7.5 is a good game, 8 a really good one and 9 an extremely good one (about 200 per regular season). The best player of a season averages about 8.6; in averages a game counts for 10 at most. A 10 is one fixed line (about 23 per regular season) and 10+ ("Legendary", the exact score 12 or more) has 7 games since 1996-97. Colours run red, orange, yellow, green, blue, dark blue, always as a dark tint with a clear edge; 10 blends softly into purple, 10+ is purple. Averages have two decimals, single games one. The exact score is kept for sorting and averages. Shown as the season average at the top of the Player page, and in career and game logs, box scores, game cards and previews, rosters, Compare, Saved and advanced search | Done |
| 14 | Players page, above Compare: a season's top 20 by performance score or another stat, per game or in total, regular season or playoffs; expands to 200. Averages need half of the busiest player's games, percentages also a minimum of attempts. A remembered option hides players with under 70% of their team's games | Done |
| 15 | Favourite players: a star on the Player page; Home and Saved show each one's latest game (saved comparisons are only on Saved). Box scores and rosters sort by any heading, by performance score at first. Compare: a card per player in the colours of the team they are shown with (that season's; the other team colour or a spare one when two would look alike), two players side by side with bars growing outwards. Search reads many more everyday wordings and small typing slips, and names what it can't do. Games still being played stay out of results and averages | Done |
| 16 | Games: a Monday to Sunday strip above the cards with each day's number of games. A click shows that day, days without games can't be picked, and the arrows at its ends move a week, skipping weeks without games | Done |
| 17 | Live scores on the game cards (Games, Home) and the Game page: score, quarter and clock from ESPN's public scoreboard, matched to our games by day and teams. One request for the whole day every 30 seconds, only while the window is on screen and a stored game has tipped off without a result; failures back off. They are never stored: when a game ends the normal NBA.com sync fetches its result. NBA.com's own scoreboard isn't used: on 21 Dec 2026 it changed only about every five minutes and was at least three minutes behind ESPN's | Done |
| 18 | Polish after live scores: true shooting (TS%) among the box score's More stats; win and loss badges on Standings painted like performance scores, with the streak as one, and strips marking playoff and play-in places; one status in the title bar (a running update, then live games, then the age of the stats) with a progress ring in place of the refresh icon; settings for live scores, syncing when a game ends, full box scores and the standings' first view; F5 and Ctrl+F. | Done |
| 19 | Cards and speed: team cards (Teams, Saved) are neutral, with the logo on a small tile of the team's colour beside the record, streak and place; player cards (Saved, and Your players on Home) stand the player's photo on the same tile (full-card colours with a large faint logo were tried and were too busy); comparison cards with each player's photo and averages. Standings, Players, Teams and Saved are kept between visits: a new visit still opens afresh and Back restores the view, but only rows that changed are drawn again, also during a sync. A theme change drops the kept pages. In a narrow window the title bar leaves out the name and status to keep the search box usable. | Done |
| 20 | Rosters: a team's Roster tab shows its players as cards (photo on a tile of the team's colour, position, performance score, points, rebounds, assists, minutes, shooting, plus-minus) with a sort picker, or as a list with photos and positions sorted by its headings. The page has a switch between them, kept with Back and Forward; Settings has the view rosters open in (Cards by default). Positions come from NBA.com's player index, fetched with the players at most once a day and kept in `players.position`; a player without one shows none. Days on the team calendar are tinted nearly evenly with the opponent's colour. | Done |
| 21 | Playoffs, a sidebar tab: every season's bracket since 1996-97 with each series' games and best players, the bracket as it would be today before the playoffs start (a pairing opens the team comparison), playoff leaders, and every champion. Two-sided when wide, a list by round when narrow | Done |
| 22 | Player page: a season picker on the Overview with averages, a game by game bar chart (performance score, points, rebounds, assists or minutes), splits (home, away, wins, losses, months) and career highs. The Career table names every team of a season, the one with most games first, with a row for each after a trade; regular season or playoffs; a whole-career row | Done |
| 23 | Records and milestones in advanced search: before anything is asked, the page shows the holders of single-game, streak, total and best-season records and how many reached each milestone, for this season or since 1996-97; each opens its full list. Questions can ask about games in a row ("longest streak of 30 point games", "current winning streaks") | Done |
| 24 | Favourite players on Saved are player cards with the averages of the last season they played in; Home shows a favourite player's latest game only when it was in the past three days, and hides the section when nobody has played. NBA Cup winners in a closed list below the champions on Playoffs, each opening the final | Done |
| 25 | Search look and reading: the suggestion list blurs the page behind it and unrolls from under the box, like the Store's. With Advanced on, the search box and its button take the colours of Windows' own AI search (gradient under the box, around the button and on the icons). Obvious typing slips are read as what was meant, even when the slip is a player's name ("all ime"). Questions can name positions, playoff rounds, one stat against another, "last time" and all-time totals, and far more everyday wordings. What Pivot has no data for is said, with the reason. The on-device model now rewords a question the reader is stuck on instead of filling in a form, and the page shows its wording | Done |
| 26 | All of NBA history 1: a stat that wasn't recorded is stored as missing, never as 0; seasons from 1946-47 download once in the background | Done |
| 27 | All of NBA history 2: player, team, game, standings and Compare pages for old seasons, former franchises, and the era filter | Done |
| 28 | All of NBA history 3: advanced search and records over every season | Done |
| 29 | All of NBA history 4: playoff brackets in their old formats, performance scores from 1983-84, every champion since 1946-47, and the franchises ranked by titles | Done |
| 30 | Advanced search knows what a season and a playoff series are. Seasons, playoff runs and series asked for as such are listed as averages or totals per season or series, never as single games; a player with a season gives that season's averages. Playoff questions take a round (with its conference), game number, elimination, closeout and deciding games in every season since 1946-47, and each playoff row says its round and game. Also NBA Cup games, players against each other, rookie seasons, team seasons by wins, and several seasons side by side ("2016 and 2022 curry seasons") | Done |

**Team logos and player headshots (added 2026-12-18, owner's request).** Show team logos in Standings, team pages, game pages and Compare, and player headshots on player chips, the player page and search results. Images come from NBA.com's public image CDN, keyed by the `TEAM_ID` and `PLAYER_ID` already stored. Each one is downloaded the first time it's shown, through the same paced client rules, then cached on disk so it works offline. Show initials or the abbreviation until an image arrives, and when none exists. Plan 2 already uses `PersonPicture` for players, so headshots can be added there without layout changes. Planned for Plan 5, or earlier if a plan touches those screens anyway.

**More for Plan 5 (added 2026-12-20, owner's request).**
- **Sync control:** a Refresh button that syncs on demand, with a "Last updated…" time beside it, and a "Sync on startup" toggle (on by default) that turns off the automatic sync at launch.
- **Layouts that use the space:** pages are mostly one long column today (the Game page especially), so you scroll a lot on a wide window. Use two columns where there's room, for example the box score beside the game-flow graph and summary, and fall back to one column when the window is narrow. Every page must adapt properly when the window is resized.
- **Fix the layout shift:** on a wide or maximised window, content sits too far to the right instead of being placed consistently. Content should be laid out the same way on every page at every width: either centred with a sensible maximum width or anchored left. No page should jump sideways.
- **Back and forward navigation:** back and forward arrows in the shell, backed by a navigation history that restores each page with its parameters (season, tab, selected game). Alt+Left and Alt+Right shortcuts, plus the mouse back and forward buttons.
- **Compare players:** a wider player search box. Each player picks their own season, so you can compare, say, 2005-06 Kobe with 2015-16 Curry, instead of every player using one shared season.
- **Team colour washes (logos come before headshots):** within the logos and headshots work, team logos come first. Use WinUI 3's Mica and Acrylic materials to give pages a team identity, so screens look different from each other:
  - A team page gets a soft gradient of that team's colours, for example Celtics green, blended into the Mica background.
  - A game page has the away team's colour bleeding in from the left and the home team's from the right.
  - Text must stay readable: keep the wash subtle, check contrast in light and dark themes, and use the same `TeamColors` pairing rules as the accents.
  - Respect the system transparency setting, and fall back to a plain tint when Mica isn't available.
- **rTS% (relative true shooting):** a new player stat, defined as the player's TS% minus the league-average TS% for the same season and season type. Show it with a sign, for example +4.2. The league average comes from the synced player lines. Add it to the player page, Compare and the league stat lists.

**All of NBA history (added 2026-12-22, owner's request; built 2026-12-22).**
- **What NBA.com has:** every game since 1946-47 with its score and each player's points, field goals and free throws. Other stats begin later:

  | Stat | First season |
  |---|---|
  | Assists (season totals) | 1946-47 |
  | Rebounds (season totals) | 1950-51 |
  | Minutes | 1951-52 |
  | Steals, blocks, offensive and defensive rebounds | 1973-74 |
  | Turnovers | 1977-78 |
  | Threes | 1979-80 |
  | Complete box score for every game, except plus-minus | 1983-84 |
  | Plus-minus and play-by-play | 1996-97 |

- **Missing is not zero (decided):** a stat nobody recorded shows as a dash and never counts in averages, limits or records. Where the game logs have gaps, the official season totals are used.
- **Titles by team:** the Champions tab has a second list that ranks the franchises by championships, with the years, the names they won under and their Finals; franchises with none are listed too.
- **Performance scores (decided):** from 1983-84 on and none before, because with fewer stats the score would be much less accurate.
- **Era filter (decided):** a control in search and in the other filters (Players, Compare, records, Playoffs) that keeps only players and stats of one era: all seasons, complete box scores (1983-84 on) or play-by-play (1996-97 on). The choice is remembered.
- **Download:** about 200 to 300 requests, once, in the background through the usual paced client; an estimated 5 to 15 minutes and 70 MB. The app stays usable, and the download carries on where it stopped.
- **Watch for:** 15 former franchises; standings by division, as old seasons have no conferences in the data; no photo for most old players; all-time records are slow to work out (about 16 s when measured), so they are worked out ahead of time; playoff formats before 1983-84. The ABA is left out.

## Page polish (December 2026)

- **No coloured strips (decided):** a team's or player's colour is never a bar beside a card or under a name. It shows as the header's surface, a small dot by the name, a tint behind the better number, or a data bar.
- **Games:** the week is one bar of days with their number of games; the day shown is marked like a selected tab. A Today button appears when another day is shown.
- **Team overview:** one line for the season, then the team's stats with their place in the league, beside the next and latest games.
- **Comparisons:** both sides face each other in short sections, and the better number is marked. For players, makes and tries stand beside their percentage instead of in rows of their own.
- **League places on the player page:** each main number shows its place that season, ranked exactly as the Players tab does (half of the busiest player's games, and a minimum of shots for percentages).
- **Page backgrounds:** a team's or game's colours are drawn at half the screen's own pixels, off the UI thread, over the small picture that shows at once. The grain is half a colour step: no bands and no visible speckle. Cards keep the small picture.
- **"Last" in advanced search:** "last game", "last win" and "last beat" mean newest first over all seasons, for the players or teams named; "last 5 games" stays a period. Two teams side by side are one against the other.
- **Who read the question:** every advanced search says whether the built-in reader did it, the on-device AI helped, or it tried and changed nothing. Settings shows how often it was asked and helped; only those two counts are kept.
- **Week arrows (decided):** the arrows beside the week go to the next or previous day with games, so Sunday is followed by Monday. They do not jump a week.
- **Game cards:** no outline in a team's colour; a favourite has a small star by its name. Before tip-off the start time stands where the score will be. On Home, the cards of your teams also give the day and each team's record and place.
- **Opening a team or game page:** the page is not zoomed in, because rescaling the background on every frame makes its grain shimmer. The background fades in where it stands and the content comes in once, complete. "Loading team…" shows only when a load takes longer than 0.4 s.

## Performance (measured 22 December 2026)

- **At rest:** about half a percent of one processor core, on screen or minimised. Live scores ask only while a game is on and the window is on screen.
- **Memory:** about 170 MB on Home, 350 to 420 MB once every page has been opened, and level from there. The app's own data is 7 MB of it; the rest is Windows' drawing memory. No page is leaked: Standings, Teams, Players and Saved are kept on purpose, one of each, so they come back at once.
- **Installed build (decided):** `tools/install.ps1` installs the optimised, precompiled program files. Home fills in 1.5 s instead of 2.3 s, and pages open about twice as fast the first time.
- **Tried and dropped:** giving memory back while minimised. It freed 15 MB of 277 and made coming back slower.
