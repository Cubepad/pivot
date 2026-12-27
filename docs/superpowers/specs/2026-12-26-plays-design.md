# Plays on the game page

Every play of a game, in a list on the Overview.

## Behaviour

- The plays are on the left. The quarter scores, the leaders and, under them, the game flow are on the right. The list is as tall as the right side and scrolls by itself. In a narrow window it comes last.
- All plays or only the scoring ones, of everyone or one player, of the game or one quarter or overtime. The filters go together. A player's plays are all they had a part in: also their assists, and coming on and off.
- The latest first, from the end of the game back to the tip-off. While a game is on, new plays come in without moving a reader who has scrolled.
- Back brings the filters back.
- A shot, made or missed, is a link: it opens the Shots tab on that player's shots, with that one ringed, described and the others faint. Picking another player, quarter or tab ends it.
- Games before 1996-97 have no plays, and keep the layout they had.

## Sources (tested 26 December 2026)

| When | Source | Checked |
|---|---|---|
| Finished | NBA.com `playbyplayv3`, the request the game flow already makes | 145,249 plays of 285 games; a 1996 game has the same fields |
| On | ESPN `summary`, already asked for | Its own wording, with everyone's ids |

- NBA.com gives an id only for the player who acted. Assists and who came on are found by the way the text writes a player, learned from that player's own plays ("Doncic", "Jal. Williams"): all but 9 of 15,068 assists. The rest show, but not under the player.
- Its shorthand is put in plain words: "MISS Collins 25' 3PT Jump Shot" is "Collins misses 25' 3PT jump shot". Replays are left out, as they say nothing.
- `game_plays` holds a finished game's plays, compressed: 6 KB a game. Games opened before are asked for once more.

- The plays and the shot chart share no id. A shot is found by player, period, clock and made or missed: each of 2,031 plays in 12 games, from 1996-97 to 2026-27, found its own.

## Not included

Jumping from the game flow to a moment in the list.
