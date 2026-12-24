# Mini player

Follow one player's game in a small window while doing something else.

## Approaches

- **A window of its own (chosen).** Stays above other apps, goes to another monitor, and goes on while Pivot is minimised.
- **A panel inside Pivot.** Less work, but it covers Pivot's pages and is gone when Pivot is minimised or covered.

## Behaviour

- A button beside each player in a box score opens it, for games that are on and finished ones. The same player again brings the open window back. Players Pivot doesn't know have no button.
- From the top: name, score and clock; the quarter picker; the shot chart; the performance score and stats. The picker filters the chart. The stats are for the full game, as ESPN's box score has no quarters.
- It stays on top unless unpinned, and can be resized. Too low for the chart, it shows only the stats; so do games from before 1996-97, which have no shot charts.
- Any number can be open. Closing Pivot closes them; minimising it doesn't, and live scores go on while one is on screen.
- After the game NBA.com's box score, performance score and shots replace ESPN's, as on the game's page.

## Parts

- `MiniPlayers` (app): opens, follows and closes the windows. Players of one game share a `GameViewModel` and a `GameShots`.
- `MiniPlayerWindow` (app): shows them.
- `GameShots` (core): ESPN's shots until NBA.com has them; also used by the game page.
- `SharedSummaries` (core): the page and the mini players of a game share ESPN's answers, kept for 10 seconds.

## Not included

Where the windows were is not remembered between starts. Some full-screen games cover them.

## After trying it (23 Dec, evening)

- The player's photo stands in the title bar, and the game page's blend of the two teams' colours is the background (a trial; the Team colours setting turns it off too). The window starts at 420 × 660 and is at least 400 wide, to fit the photo.
- Minutes in a game are whole everywhere ("37"), as nobody publishes the seconds. A team's totals have none: both teams play the same.
- Monthly and weekly awards say when: `player_awards.dates` (schema 17). Players who have one are asked about again after the update.
- The team colours stay. A mini player opens in the bottom right corner of the screen the app is on, the next ones to the left of it (`MiniPlaces`).
- A live game's page says it is loading until ESPN's first answer, with its tabs in place, and says so when that answer fails.
