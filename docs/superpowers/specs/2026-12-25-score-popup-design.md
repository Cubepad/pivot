# Score popup

One game's score in a small window in the corner, which stays when Pivot is closed.

## Behaviour

- A button on the cards of today's games and on their pages opens it, in the bottom right corner. It doesn't take the focus.
- It shows the quarter and clock, both teams with their scores, and each team's top scorer with points, rebounds and assists. Before tip-off: the tip-off time and the teams' names. After the game: "Final", until it is closed.
- It stays on top, has no title bar and no taskbar button. Dragging moves it; a click opens the game's page in Pivot. Close and a menu appear when it is pointed at; the menu, also on a right-click, switches to another of the day's games.
- One at a time: another game takes its place.

## In the background

- **Only an open popup or mini player keeps Pivot running (chosen).** Closing Pivot then hides its window; closing the last small window ends Pivot. Nothing runs unseen.
- **A tray icon.** A popup is two clicks away at any time, but the whole app stays in memory (170 to 420 MB measured) with no game on.
- **A helper program of its own.** The lightest in the background, and the most work. Possible later, together with player alerts.

Starting Pivot again while it is hidden, or open, brings back the one that runs.

## Parts

- `ScoreCard` (core): what the popup shows, from the game's view model. `ScorePopups` (core): which games can have one, and the menu's games.
- `ScoreWindow` (app): the window. `MiniPlayers` opens, follows and closes it, as it does the mini players: a game is followed once for all its windows.
- `ScoreButton` (app): the button on cards and the game page.

## Not included

Some full-screen games cover it.

Its place, what happens when a team scores and closing after the game: `2026-12-26-score-popup-improvements-design.md`.
