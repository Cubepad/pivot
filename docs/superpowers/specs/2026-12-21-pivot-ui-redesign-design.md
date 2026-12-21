# Pivot UI redesign: design

Date: 2026-12-21. This builds on the main spec, `2026-12-17-pivot-design.md`, and on Plans 1–6, which are merged.

## Intent

The app works, but the owner finds it hard to scan.
- Pages waste a lot of space. Content sits in a narrow column pinned to the left, rows are thin and stretch the full width, and empty areas are large.
- Different kinds of information look alike. For example, both teams' stats after a game look the same.
- Long pages make you scroll through everything at once.

The goal is an app you can understand at a glance. Use team colour and size to tell things apart, use the screen densely, and use one design language on every page. The owner named the **Microsoft Store** as the reference:
- search centred in the title bar, with recent searches;
- a fixed icon rail with labels under the icons;
- full-width grids of rich cards;
- soft acrylic material instead of flat gradients.

## Goals

The owner's checklist:
1. The same layout on every page.
2. Better use of screen space.
3. Easier to read, with a clear order of importance.
4. More polished tables and charts.
5. Clearer feedback when you hover, press or select something.
6. One design language across the app.
7. No large empty areas.

## Non-goals

- No new statistics or data sources, apart from the last-10 results, which come from data already synced.
- The Game page's own play-by-play and full flow chart stay as they are, except for the header and box score styling described under Plan 8.
- No accounts and no cloud sync. Favourites are stored locally.

## Anti-goals (it fails even if it works)

- **Colour banding:** visible bands in any team-colour wash. The Plan 6 wash failed for this reason.
- **Over-spreading:** content spread so far across a wide window that the eye has to travel. Filling the width means more items or columns, not wider rows.
- **Slow logos:** logos that visibly pop in on every visit to a page.
- **Inconsistency:** some pages animating in and others not, or a page left in the old style.

## Constraints

- Everything in the main spec still applies: WinUI 3, .NET 10, packaged, offline-first, 0 warnings, Core logic unit-tested.
- Light, dark and "transparency effects off" must all look right.
  - With transparency off, acrylic falls back to a solid tint. That fallback must not band either.
- Keyboard and Narrator use must keep working.
  - The hover preview also needs a keyboard route, on focus.
  - Every card keeps a meaningful accessible name.

## Approaches considered

**Space**
- (a) Keep the capped-width column and make rows denser.
- (b) **Chosen:** remove the width cap and lay content out in responsive card grids that add columns as the window widens, like the Store.

Option (a) can't remove the empty right side on wide windows, which is the owner's main complaint.

**Team colour without banding**
- (a) The Plan 6 approach: low-alpha linear gradients. They band.
- (b) Gradients with a dithering noise texture over them.
- (c) **Chosen:** team colours under an acrylic layer, as the owner expected. Acrylic's blur and grain hide the banding.

Each page header gets real in-app acrylic (`AcrylicBrush`) tinted by the team colours. Cards in a grid may number 15 or more, and in-app acrylic on every card can be expensive. Plan 7's builder measures this:
- If acrylic cards scroll smoothly, they use acrylic.
- Otherwise cards use (b): a pre-made grain texture over the gradient, chosen to look the same.

Both routes go through one shared "team surface" control, so pages never care which is used.

**Splitting the work**
- One huge plan.
- **Chosen:** three plans in order. Plan 7 builds the frame and shared pieces that Plans 8 and 9 use.

## Plan 7: the app frame and design system

**Search in the title bar**
- The search box moves out of the sidebar into the centre of the title bar, as in the Store, about 600 px wide at most.
- Clicking or focusing the empty box shows **recent searches**, the last 8 chosen results, newest first, kept in settings.
- Choosing a recent item opens it directly. Typing replaces the recents with live results, which work as they do today.

**Fixed rail sidebar**
- `NavigationView` switches to the Store's style: a narrow rail of icons with a small label under each, and no expand or collapse button.
- Items: Home, Games, Standings, Teams, Compare, Saved. Settings sits at the bottom.

**Sync status and refresh**
- These move to the right end of the title bar.
- A small status area shows a spinner while syncing and "Updated 3:42 PM" when idle, with the refresh button next to it.
- The sync error bar stays at the top of the content.

**Page transitions**
- Every top-level page animates in the same way when chosen from the rail. Today Compare and Teams don't.
- Back and Forward keep their current behaviour.

**Faster logos**
- Decoded logos are kept in memory for the session, keyed by team and season, so a logo seen once appears instantly everywhere after that.
- The first load still reads from disk off the UI thread, as today.

**Compare headshots**
- The player's initials no longer show through a transparent headshot. The initials appear only when there is no photo.

**Shared design pieces**, used by Plans 8 and 9:
- **Spacing:** one spacing scale.
- **Page header:** a style with a big logo or photo, title and key numbers, on a team-tinted acrylic surface.
- **Card:** a style with rounded corners, a subtle border, and hover and press states.
- **Team surface:** the banding-free control from the approaches above.
- **Grid:** a responsive card grid.
- **Tables:** a table style with a team-colour accent, and a W/L chip style.

**Width cap removed**
- The maximum-width column (`PageColumn`) is retired.
- Pages fill the window and use the responsive grid. Text-heavy blocks may still cap their own width.

## Plan 8: game cards, Games and Home, favourites, Game page header

**Game card**
- Replaces the thin game rows on Home and Games, not on the Game page.
- **Layout, at a large size:** away logo, away city or name, away score, "@", home score, home name, home logo. For example: `[HOU] Houston 106 @ 108 Toronto [TOR]`.
- **Status:** a status line under it, such as Final, Final/OT or 7:30 PM.
- **Winner:** the winner's score is emphasised.
- **Size:** about 340×120 at rest. Logos are about 48 px and scores are display-size.
- **Team colour:** the away team's colour flows in from the left edge and the home team's from the right, through the team surface.

**Hover preview**
- After hovering about 1 second, or keyboard focus for the same time, the card grows by about 1.25× in place and floats over its neighbours, without moving them.
- It shows the small game flow chart, the existing sparkline drawn larger.
- Moving away shrinks it back.
- Future games have no chart, so they don't grow.

**Games page**
- The day's games appear as a card grid filling the width. The day picker stays in the page header.

**Home**
- A card grid with favourites first, then the rest.
- The page header shows the date and the key headline in less space than today.

**Favourite teams**
- **Choosing:** a star button on each Team page header, and a star on team cards in Teams.
- **Number:** any number of favourites, stored locally.
- **Home with favourites set:**
  - a "Your teams" section at the top, with each favourite's latest result or next game as a game card;
  - their games are highlighted, with a coloured outline in the team's colour, and sorted first in every game list on Home;
  - each favourite's conference standings are always shown, with the favourite's row highlighted.
- **Home with no favourites:** a small prompt to add favourites from a team page.

**Game page header and box score**
- The header gets the same treatment as the game card: bigger logos and score, less height, and team-tinted acrylic.
- The two box score tables get each team's colour as a header band and accent, so they're easy to tell apart at a glance.

## Plan 9: Team, Standings, Player, Compare

**Team page**
- A denser, team-tinted acrylic header.
- Overview stat groups become colour-accented cards in a grid instead of long tables.
- Tighter spacing throughout.

**Standings**
- A **Last 10** column shows the team's last ten regular-season results as small W/L chips, oldest to newest left to right. W is green and L is red, and each chip also carries its letter, so colour isn't needed to read it.
- The column comes from `team_game_lines`/`games` for the season shown.
- The existing L10 record such as "7-3" stays as a tooltip.

**Player page**
- The single long scroll becomes tabs, using the `SelectorBar` the Team page already uses:
  - **Overview:** the header, this season's tiles and the bio;
  - **Career:** the career table;
  - **Game log:** the game log.
- The header stays visible above the tabs.
- The chosen tab is remembered for Back and Forward, like Team's.

**Compare**
- Less empty space: chips and the add box in one compact row.
- The comparison table fills the width, with each player's colour as a column accent.

## Left to the builder

- Exact sizes, spacing values, and hover and transition timings, within what's written above.
- Whether team cards use real acrylic or the texture fallback, decided by measuring.
- How the logo memory cache is bounded. There are at most about 31 team logos per season.
- Which transition animation to use, as long as every top-level page uses the same one.

## Owner's words, kept for reference

- Search on top like the Store, with recent searches below it when clicked.
- No expand/collapse sidebar.
- "THERE IS TOO MUCH WASTED SPACE."
- The game card format: "logo, houston 106 - 108 @ raptors raptors logo", much bigger.
- The hover preview: show the game flow preview, not the full chart.
- The Plan 6 gradient "has too much colour banding"; the owner expected "some sort of mica/acrylic effect".
- Favourite teams pinned on Home, with their games first and their standings always shown.
- Last 10 shown as W W W L L L W W.
- Compare initials showing behind the photo.
- Missing transitions on Compare and Teams.
- The player page dumps everything at once.
- Logos take too long to load each time.

## Calls made before planning (designer's calls, owner can overrule)

These answer the questions from the builder check.

**Hover preview**
- A card grows only once its flow is cached.
- Hovering or focusing a played game whose flow isn't cached starts the normal paced fetch. The card grows when the flow arrives, if the pointer or focus is still on it.
- Games marked unavailable and future games never grow.
- Clicking, Enter and tapping open the Game page as today. Touch gets no preview.
- The card grows in place with a raised z-order, not in a popup. Its growth anchor shifts toward the grid's inside at the left, right and bottom edges, so it stays within the grid's width.

**Home with favourites**
- **"Your teams":** one card per favourite, in a wrapping grid with no cap.
  - The card is the next game if one starts within 24 hours. Otherwise it is the most recent finished game.
  - In the offseason that is the last game of the latest season.
  - Two favourites playing each other share one card.
  - A game shown in "Your teams" isn't repeated in the lists below it.
- **Standings:**
  - One full conference table for each conference that holds a favourite, with every favourite's row highlighted in its team colour.
  - With no favourites, Home keeps today's East and West.

**Last 10**
- It shows the team's most recent completed regular-season games in the season shown, up to 10, oldest on the left.
- Playoff and unfinished games are excluded.
- A season with fewer games shows fewer chips. With none, it shows "—".
- The tooltip is the W-L record computed from the same chips, so the two can't disagree.

**Card grid**
- Cards stretch evenly to fill each row.
- The column count is the window width divided by a 320 px minimum card width. A card is never wider than about 440 px. With too few cards to fill a row, the grid aligns left.
- The minimum window width stays as it is today.

**Rail**
- Use `NavigationView` in `LeftCompact` mode, with a custom item template that puts the icon above the label, a fixed pane width of about 72 px, and the pane toggle hidden.
- If `NavigationView` can't be made to look like this, a custom rail control with the same items and keyboard behaviour replaces it.

**Storage**
- Favourites are stored as team ids in the existing `settings` table under key `favourite_teams`. Recent searches are stored under `recent_searches`.
- No schema migration is needed.

**Fallbacks**
- With transparency off or the window inactive, surfaces fall back to a solid tint, a single colour.
- A solid colour can't band, so no texture is needed for the fallback.

**Clashing colours**
- Accent colours go through the existing visibility and distinctness logic (`TeamBrushes.Visible`, and `PlayerColors` for players), never raw team colours.
- When both teams' colours are too close, the existing alternate-colour rule applies.

**Wording**
- In the owner's note "On the home page… the top heading with the score", "home page" is read as the **Game page**. Its header and the two box scores are covered in Plan 8.
