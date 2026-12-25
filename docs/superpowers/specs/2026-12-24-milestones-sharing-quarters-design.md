# Milestones, sharing, team and career shots, quarters in search

## Milestone watch

- Home lists up to six players within about three games of a round career number, favourites first: thousands of points, rebounds and assists, 500s of threes, steals and blocks, and hundreds of games. Only players who played in the last 14 days, and regular season numbers.
- Worked out from the stored games and official totals when Home opens, and kept until the next sync.

## Share as image

- A stat line (Home, Saved, game page), a shot chart (player, team, game) or a comparison. A preview offers Copy and Save. On the game page, stat lines are in the right-click menu of a player's name or row, as the rows have no room for a button.
- The picture is drawn by the app in the theme it is in, with twice the pixels of the preview, whatever the screen's scale.

## Team and career shots

- A team's page has a Shots tab, like a player's. The season box on a player's Shots tab has "Career": seasons that aren't stored are fetched one by one, with progress, and kept.

## Quarters and halves in search

- "In a 4th quarter", "20 point quarters", "30 point halves", "in overtime". A half is its two quarters, without overtime. All overtimes of a game count as one.
- "In a quarter" lists single quarters. "In the 4th quarter" with "most" adds them up, as it does for games.
- Part of a game has no performance score: "best 4th quarters" sorts by points, and a score asked for by name is reported as left out. Not understood: clutch time, halves of a season, and lists of games that went to overtime.
- NBA.com has these from 1996-97: `playergamelogs` and `teamgamelogs` with `Period` (or `GameSegment=Overtime`). An empty season type returns every kind of game, so a season is ten requests, about half a minute.
- Only the seasons a question is about are fetched, newest first, and the list fills in after each. The rest keep coming when the page is left. After a sync this season's new games are added, once somebody has searched its quarters.
- Stored as one row per player (team) and game with the quarters side by side: about 3.5 MB a season, some 110 MB for all of them.
- Teams have their own numbers, because team turnovers are more than the players' together.
