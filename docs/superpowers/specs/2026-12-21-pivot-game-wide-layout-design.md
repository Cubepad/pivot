# Pivot: Game tabs, larger previews, wide layouts and game labels

Date: 2026-12-21. Builds on `2026-12-21-pivot-ui-redesign-design.md`. Where the two differ, this one wins.

## Intent

The owner's feedback after Plan 8:
- The Game page is still an information overload.
- Pages do not grow to fill a large (24-inch) monitor; only the column arrangement changes. The quarter score table is the clearest case.
- Home is too small.
- The hover preview should open smoothly like a Microsoft Store card, be bigger, and show much more of the flow chart.
- Special games should say what they are ("First Round · Game 3", NBA Cup, Christmas), not only "Playoffs" or "Final".

## Non-goals

- Redesigning the Team, Standings, Player and Compare content (Plan 9). They only gain the wider page here.
- Changing what counts towards averages, records or splits.

## Approaches

| Question | Considered | Chosen |
|---|---|---|
| Game page | One page with the box score lower down; Overview and Box score tabs | **Tabs. Chosen by the owner.** The full box score is one click away. |
| Preview | Scale the card up; open a separate, larger panel over the grid | **Panel** (proposed). Scaling only enlarges the same small sparkline and blurs it as it grows. |
| Playoff labels | Store the NBA's label text; work them out from stored games | **Work them out** (proposed). Covers every season from 1996-97 with no new downloads. |

## Design

### 1. Game page
- The header (teams, score, game label) stays above two tabs: **Overview**, shown first, and **Box score**.
- **Overview:** a large flow chart; the quarter scores across the full width; each team's top three players by points, with headshot, points, rebounds and assists.
- **Box score:** both teams. Main columns first: MIN, PTS, REB, AST, FG, 3PT, +/-. "More stats" shows the rest.
- The two box scores sit side by side when both fit, otherwise stacked. Columns share the available width.
- A game that has not been played shows no tabs, as there is nothing to put in them.

### 2. Hover preview
- Opens after 0.5 s of mouse or pen hover, or keyboard focus. Touch never previews.
- A panel about twice the card's width grows out of the card over about 250 ms, above its neighbours, without moving them. It is kept inside the window at the edges.
- It shows a proper flow chart, the quarter scores and each team's top scorer.
- Leaving closes it. Clicking opens the game. With Windows animations off it appears at once.
- If the flow is not stored yet it is fetched as today; the panel shows the scores meanwhile.

### 3. Wide windows
- Remove the 1400 px limit and left anchoring on every page. Content uses the window's width, with margins that grow slightly.
- Card grids fill each row: cards stretch, and another column is added when there is room.
- Tables, the quarter scores and charts stretch. Running text keeps a readable line length.
- Text, logos and row heights step up one size at 1600 px of content width.

### 4. Home
- Larger cards, logos and standings rows, following section 3.
- The order stays: your teams, results, today, standings, saved comparisons.

### 5. Game labels
- **Playoffs, every season:** "First Round · Game 3" plus the series score after that game, such as "BOS leads 2–1". Later rounds are "Conference Semifinals", "Conference Finals" and "NBA Finals".
  A series is the games between the same two teams in one postseason; game numbers follow date order; the round is how many opponents the team has met.
- **Christmas Day, every season:** any game dated 25 December.
- **NBA Cup:** the group or knockout label from the NBA's schedule data, which must now be stored.
- Labels appear on cards, in the preview, in Games lists and in the Game header.
- The Cup final is downloaded and labelled, and is left out of season averages, records and splits.

## To check while planning

- How far back the NBA's schedule data carries Cup labels. The Cup began in 2023-24. A quick request on 2026-12-21 got no answer. Seasons without label data show no Cup label.
- Whether adding the Cup final needs a new season type so existing averages cannot pick it up.

## Success

- At 1280, 1920 and 2560 px wide, no page leaves a large empty area at the right.
- The Game page's first view fits one screen at 1920×1080.
- Playoff labels are tested against known series, including one from before 2001-02, when game ids did not encode the round.
