# Awards, shot charts and live box scores

**Why:** the three things Pivot was missing most: who won what, where players shoot from, and who has what while a game is on.

## Sources (tested 23 December 2026)

| What | Source | Checked |
|---|---|---|
| Awards | NBA.com `playerawards`, one player a request | Everyone who played in the 1970 and 2024 All-Star Games has the award |
| Draft | NBA.com `drafthistory`, one request for 1947 to now | 8,434 picks; 712 old ones have no overall number |
| Shots | NBA.com `shotchartdetail`, a player's season or a game | All 76,456 shots of 2026-27 agree with the stored box scores; nothing before 1996-97 |
| Live box score | ESPN `summary`, one game a request | 776 of 776 player lines matched by name in 36 games; two rebounds differed |

NBA.com's own live files refuse the request, so they are not used. `shotchartdetail` fails for a whole past season.

## Approaches

- **Shots:** every season up front (about 150 MB of downloads, most never looked at), or each chart when it is opened and then kept. Chosen: when opened.
- **Awards:** only when a player's page is opened, or everyone in the background. Search over all players ("who won MVP in 2011") needs everyone. Chosen: background, best-known players first, with anyone who is opened or named fetched at once.
- **Live:** ESPN writes to the screen only. Results and stats are still stored from NBA.com alone, as with live scores.

## Awards and draft

- `player_awards` holds one row per player, award and season; weekly and monthly ones are counted. `award_checks` says when a player was asked about: active players again after a week, others after a year.
- The draft is one table, replaced at most weekly.
- Left out: Sporting News awards and the IBM Award, which would read as second MVPs.
- **Player page:** an Honours card on Overview: "4x MVP", "22x All-Star", with the seasons in the tooltip. A click lists them. The bio's draft line names the team.
- **Search:** questions about awards or the draft are read by their own reader before the stats reader. A question that also limits a stat ("40 point games by All-Stars") stays with the stats reader, which says what it left out. A year means the season that ended in it; the 2004 All-Star Game was in 2003-04.
- While the background download is unfinished, a question about everyone says how many players have been checked.

## Shot charts

- A shot is a place, made or missed, two or three, a zone, a period and a clock. Kept as one compact value per player-season or game.
- This season's chart is fetched again when the stored box scores count more shots than it holds.
- **Player page:** a Shots tab with season and regular season or playoffs. "Hot spots" are hexagons: size is how often, colour is the zone's percentage against the league's. "Every shot" draws each one, made and missed told apart by shape as well as colour. A table gives each zone's makes, tries, percentage and the league's.
- **Game page:** a Shots tab, every shot, both teams or one player.
- **Compare:** each player's hot spots side by side for the season compared.

## Live box scores

- The game page follows a game that is on: box score, team stats and the lead chart, refreshed while the page is on screen.
- ESPN's players are matched to Pivot's by name within the two teams. A player who can't be matched is still listed, without a link.
- If ESPN can't be reached the last answer stays with its time; after three minutes it says it is out of date.
- Shot charts show while a game is on, from the places in ESPN's plays (whole feet; all 187 shots of one game were within a foot of NBA.com's, with the same result and zone). They are not stored: NBA.com's replace them after the game. Long misses as a quarter ends are left out, as they count for the team; with that, 639 of 647 players' shots in 31 games agree with their box score.
- Performance scores show while a game is on, for the game so far (`PerformanceScore.SoFar`), and are worked out again from NBA.com's box score afterwards. Only those are stored. Measured on every 2025-26 game without overtime: at half-time they are 0.41 from the final score on average, after three quarters 0.27.

## Not included

Injuries, notifications, shot charts for teams, career shot charts, and awards combined with game stats in one question.
