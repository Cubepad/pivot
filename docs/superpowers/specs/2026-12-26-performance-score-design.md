# Performance score, like Sofascore's

Pivot's score agrees with Sofascore's ratings. The first version (a plain sum, fitted to 625 ratings) was 0.13 apart on average. This one was fitted to 9,708 ratings and is 0.05 apart, of which about 0.025 is only their rounding.

## What Sofascore says

They publish no formula. Their articles ([how it works](https://www.sofascore.com/news/how-the-sofascore-rating-works-in-basketball), [launch](https://www.sofascore.com/news/sofascores-basketball-player-ratings-the-new-era-of-basketball-analytics)) say that everyone starts at 6.5 on a scale from 3 to 10 and that a low-scoring game counts for more. Everything below is worked out from the ratings.

## What their ratings show

The ratings: 432 players' pages, 985 games, from the end of 2025-26 to 25 December 2026, joined to NBA.com's box scores and exact minutes.

**1. The box score is added up.**

| | Counts |
|---|---|
| Two, three, free throw made | 0.158, 0.259, 0.072 |
| Two, three, free throw missed | −0.0718, −0.0735, −0.072 |
| Rebound, offensive and defensive | 0.05, 0.0355 |
| Assist, steal, block | 0.11, 0.0862, 0.0855 |
| Turnover, foul | −0.0973, −0.037 |
| Sixth foul, on top | −0.365 |
| Plus-minus, a point, up to 16.5 either way | 0.0098 |

**2. The sum is stretched to the end of the player's band of minutes.** The bands end at 10, 16, 24 and 36 minutes, and the last at the minutes of whoever on the team played the most. 20 minutes count as 24, so 1.2 times. In a team where nobody reached 36 the fourth band ends at 30.

**3. It is scaled for the game.** Everything good that everyone in the game did, less everything bad (each thing counts one, points by the point), is about 200 in a normal game. The scale is 200 over that, never above 1 or below 0.8.

**4. A few things are added as they are:**

| | |
|---|---|
| 40 points, 12 assists, 18 rebounds | 0.19, 0.22, 0.11 |
| 5 steals, 5 blocks, 7 offensive rebounds | 0.14, 0.16, 0.14 |
| 7 turnovers | −0.145 |
| 7 or more threes tried and at most a fifth made | −0.217 |
| 8 or more threes tried and at least three quarters made | 0.235 |
| 15 or more shots and under 22% made | −0.204 |
| 15 or more shots and at least 75% made | 0.2 |
| How the team did without the player, a point, up to 19 either way | −0.0052 |

**5. All of that is added to 6.** What falls under 6 counts two and a half times. The least is 3, the most 10.

No sign of: winning, position, home court, double-doubles, playoffs or when a play happened.

## Checks

| | Apart on average | Within 0.1 as shown | Within 0.2 | Over half a point |
|---|---|---|---|---|
| All, 10 or more minutes (9,091) | 0.048 | 97% | 99.5% | 6 |
| Players it wasn't set on (five parts in turn) | 0.048 | 97% | 99% | 7 |
| Games it wasn't set on (five parts in turn) | 0.048 | 97% | 99% | 7 |
| Rated 8 or more (915) | 0.046 | 98% | 99.9% | 1 |
| Rated under 6 (907) | 0.10 | 77% | 95% | 5 |

- 2007-08, which it wasn't set on: Kobe Bryant averages 7.99 (Sofascore: 8.00) and Chris Paul 8.53 (8.55).
- `Fixtures/sofascore_games.csv` has nine whole games with 13 ratings for the tests.

## Exact minutes

The game logs round to whole minutes, which says nothing on the edge of a band: with them only 94% are within 0.1. The update gets the exact ones from `playergamelogs`: one request for each season from 1996-97, once (all of them take one to four minutes), and for the current season from the first game without them. Until they are there, and in older seasons, a player on an edge gets the middle of its two sides. A time more than a minute from the log's is left out. The minutes the app shows stay whole.

## Live

Read from Sofascore's pages on 26 December 2026 while games were on:

- A third of the way into two European games the ratings go by what the players did so far.
- From late in the third quarter of an NBA game they carry everything on to the end: minutes, plus-minus and the whole game's numbers.
- Just after half-time of another European game they were in between.

So Pivot takes the numbers as they are for the first third of a game, carries them on from 70% of it, and moves from one to the other in between. That is 0.11 and 0.12 apart in the NBA game, and 0.13 and 0.19 in two European ones. No NBA game was read in its first half.

## In Pivot

- One calculation in C# (`PerformanceScore`) for stored and live games. `RefreshScores` runs it over a season and writes what changed.
- 10+ is still the exact score 12: the scores past 10 are stretched so that eight games since 1996-97 have it.
- Under 10 minutes there is no score, though Sofascore rates from 6.
- Before 1996-97 there is no plus-minus: the player's part of the margin by minutes stands in for it.
- Migration 22 adds the column `seconds` and works out all 928,362 scores again, in about 7 seconds.
