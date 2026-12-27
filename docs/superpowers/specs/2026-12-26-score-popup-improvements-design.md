# Score popup: place, scoring, closing and memory

All five parts are built. It follows `2026-12-25-score-popup-design.md`.

## 1. Where it opens

A new row in Settings, under Live scores: **Score popup**, "Where it opens on the screen". One list:

- **Where I left it** (default). Bottom right until it has been dragged for the first time.
- Bottom right, Bottom centre, Bottom left, Top right, Top centre, Top left.

Behaviour:

- Changing the setting moves an open popup at once.
- Every drag is remembered when it ends, whatever the setting, so switching to "Where I left it" later works. With a fixed place chosen, a drag moves the popup for this time only.
- A fixed place is on the screen Pivot is on. "Where I left it" is on the screen it was left on, or on Pivot's when that one is no longer connected.
- The place is kept as a share of the free room (0 to 1 across, 0 to 1 down), not in pixels. A corner stays a corner after a change of resolution, scaling or taskbar, and the popup can never open off the screen.
- At a fixed place it moves aside for mini players already there. Where it was left, it opens exactly there.

Code: a `PopupPlaces` in `Pivot.Core/Layout` (place to share and back, with tests); `PopupSpot` for where it was left; two settings in `AppSettings`, `live.popup_place` and `live.popup_left_at`. Reset puts the first back and forgets the second. `ScoreWindow.ShowNear` asks for the place and saves it after a drag.

## 2. When a team scores

- The team's row lights up: in quickly, held for about 2 seconds, out over 1 second.
- The new score slides up into place as the old one leaves, about 0.3 seconds.
- For as long as the light is on, who scored stands in the top scorer's place: "+3 Jalen Brunson, now 27 pts", or two scorers under each other. The plus sign sets it apart when the scorer is also the top scorer. ESPN often has the score one look, about 15 seconds, before the scorer: the row then lights up again with the name.
- With animations off, in Pivot or in Windows, the row still lights up and goes out, without movement.
- The light is a neutral tint of the text colour. The popup's background already carries both teams' colours, so a band in the team's colour would hardly show.
- Only for points gained since the last look at the same live game. Not in the first 5 seconds after the popup opens or switches games (the box score may be a basket ahead of the scoreboard), not after "out of date", and not when a score is corrected downwards. If both teams scored in between, both rows light up.
- Scores are fetched every 15 to 30 seconds, so this follows the basket by that much, plus the feed's own delay.

Code: `ScoreWatch` in the core compares each look with the one before and says who scored, with tests. `ScoreWindow` plays it, using `Motion`.

## 3. Closing after the game

The popup closes itself when all of these have held for 30 minutes:

- its game is final, or postponed;
- Pivot's window is closed (hidden), not merely minimised;
- nobody has pointed at the popup, moved it or switched its game.

The 30 minutes start again when any of these changes, so closing Pivot long after a game doesn't take the popup away at once. They also start again when the PC wakes from sleep: the final score should be seen first. A sync that is still running finishes before Pivot ends.

This is for the popup only. A mini player left open still keeps Pivot running.

Code: a small `PopupRest` class in the core that is told the time and the state and answers "close now", with tests. `MiniPlayers`' timer asks it.

## 4. Lighter while hidden

### What was measured

A copy of today's code, built like the installed app, with a copy of the real database. Ten pages were visited, the popup was opened and Pivot was closed. MB, 26 December; "RAM" is what Task Manager shows. "Reserved" is all the memory Windows has promised the app, in RAM or not, and is the honest measure of what was really given back.

| | RAM | Reserved | Graphics |
|---|---|---|---|
| Hidden, as today (9 runs) | 251-266 | 299-313 | 115-133 |
| Hidden, only Home was visited | 119 | 150 | 76 |
| Page, pictures and window contents released | 184-191 | 214-229 | 115-128 |
| The same, and Windows told to take the RAM back; 2.5 minutes into a live game | 84 | 267 | 65 |
| **A Pivot with only the popup, 75 seconds of a live game** | **69-84** | **96-112** | **25** |

- Dropping the page and the pictures alone freed almost nothing. It took a full clean-up (.NET garbage collection) and emptying the window as well.
- Asking Windows to take the RAM back (`EmptyWorkingSet`) looks spectacular in Task Manager, 3 MB, but most of it is only moved to compressed memory or disk, and it comes back as the popup works.
- Really closing the main window instead of hiding it freed no more than hiding: 243 MB RAM, 288 reserved.
- .NET's own memory settings have little to offer: its heap is only about 20 MB of the total. The rest is the window system and graphics.
- Opening and closing 30 popups added about 25 MB, and visiting the same ten pages again added 46 MB, then 10. Neither matters for an evening.

Microsoft's advice agrees: free caches and graphics when the window can't be seen, after a few minutes of disuse, and keep what is slow to rebuild ([Learn](https://learn.microsoft.com/windows/apps/performance/disk-memory)). WinUI also has a known leak while a window is resized, in some gradient brushes ([issue 13344](https://github.com/microsoft/microsoft-ui-xaml/issues/13344)). Its fix was merged on 22 December into a development branch; take the Windows App SDK release that has it when it comes.

### Options

- **Restart as the popup alone (recommended).** A minute after Pivot is closed with only the score popup open, Pivot starts itself again with nothing but the popup, in the same place, and the old copy ends. About two thirds less memory, all of it really given back. The same program and the same code, so nothing extra to build or ship.
- **Empty the hidden window.** Releases a quarter of the memory. The window has to survive being taken apart and put back: title bar, search box and page state all hook into it.
- **A helper program.** A WinUI helper would need about what the popup alone needs, since that is what it would be. It would save little more, for a second program to build and update.

### How the restart works

1. Pivot is closed with the popup open: the window hides, as today. Clicking the popup in the first minute brings it back at once, as it was.
2. After a minute, if no sync is running, no mini player is open and the popup isn't being pointed at or its menu open, a new Pivot starts with the game and the popup's exact place.
3. The new copy shows its popup, takes over as "the running Pivot", and the old one ends. If the new one doesn't report within 10 seconds, the old one stays and nothing is lost.
4. The new copy makes no main window and skips the start-up sync and the warming of logos and averages. It follows live scores itself; that timer is in `MainWindow` today and moves out.
5. A click on the popup, or starting Pivot, makes the main window then: 0.4 to 1.2 seconds measured, against about 0.1 for a hidden one. The Back history is gone, as after any start.

### The trial

Run on 26 December as a separate installed app with a copy of the data, and as the standalone .exe. It worked, and the restart was built the same day.

- The new copy keeps the package's identity and data folder, and takes over as the Pivot that runs.
- RAM went from 235 to 74 MB after a visit to eight pages, and from about 130 to 74 with only Home visited. The standalone .exe: 132 to 68.
- The new popup is there 2 to 3.5 seconds after the hand-over begins, in exactly the same place, also on a second screen with another scaling. The old one stays until then.
- Recorded about every 20 ms, the swap can't be seen. That took keeping the new window out of sight (cloaked) for 0.3 seconds, until it and its logos are drawn, and switching off Windows' opening animation. Without the first there is a black flash, without the second a small zoom.
- The window in front keeps the focus.
- Opening Pivot from the popup alone took 0.5 to 0.8 seconds in an unoptimised build. Starting Pivot from the Start menu meanwhile opens it in the same copy.
- When the new copy fails to start, the old one stays with its popup.
- A stats sync in the popup-only copy leaves it at 123 MB. It then hands over to a fresh copy again.

### As built

`LightRestart` does the hand-over, `PopupAlone` in the core decides when, and `App` runs either way. Beyond the plan above:

- The new copy first says it is ready and waits for a go. If Pivot was opened, or the popup moved or used in the meantime, the old copy stays and tries again ten minutes later. The same goes for a new copy that can't get the live score the old one shows.
- While a finished game's result is being asked for, Pivot doesn't restart: how often it asked is only known in memory, and a fresh copy would ask NBA.com at once, over and over.
- The half hour after which a forgotten popup closes goes on across the restart.
- The popup alone doesn't do the periodic sync from Settings. It is caught up on when Pivot is opened.
- In the new copy the popup often wasn't on top of other windows although `IsAlwaysOnTop` said so. The first trial missed it, as nothing lay under the popup. Switching it off and on once the window is shown repairs it; checked with a green window underneath.
- A `DispatcherQueueTimer` that nothing holds on to can stop. Both timers are fields.

## 5. Another game

A slim line in the popup names one other game: a label, the teams with their score, and the time. A click puts that game in the popup, and the small cross stops this game from being mentioned again until Pivot is closed.

- **Close game**: another game is within 5 points in the last 5 minutes of the fourth quarter, or in overtime. It lights up once when it appears. It stays until the game is 9 points apart or over, so it doesn't come and go with every basket.
- **On now**, only when the popup's own game is over: a game that is being played, the closest one first.
- **Next**, only when none is on: the next game today. One that should have started over half an hour ago is left out.
- A favourite team's game goes first in each. A game that is mentioned stays while it qualifies.
- Two switches in Settings, under Live scores, both on by default: **Close games in the popup** and **Next game in the popup** (On now and Next). They work at once on an open popup.
- The score never moves. In the lower half of the screen the line is above it and the window grows upwards; in the upper half it is below. The remembered place is that of the score alone.
- The restart as the popup alone takes along which game is mentioned and which were dismissed.
- No extra traffic: the scoreboard that is fetched anyway has every game.

Code: `PopupHints` in the core decides, with tests. `MiniPlayers` asks it every 15 seconds and when scores or the two settings (`live.close_games`, `live.next_game`) change. `ScoreWindow.ShowHint` shows it.

## Order

1. Commit what exists. The popup and today's plays and performance score work are both uncommitted and share `App.xaml.cs`, `AppServices.cs`, `GamePage` and `README.md`.
2. Place, then scoring, then closing. Each is small and useful by itself.
3. The restart (built). It comes last because it uses the place and the closing rule.

## Checks

- Core tests: every place on screens of different size and scaling, a screen that is gone, who scored, and each reason for the 30 minutes to start again.
- By hand: dragging, right-click and a second screen with other scaling, which are still untested; the highlight in light and dark, over pale and dark team colours, and with animations off.
- The memory table again with the installed app, before and after.

## Not included

A helper program, player alerts, several popups, more stats in the popup, opening by itself for a favourite team. A setting for the 30 minutes.
