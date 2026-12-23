-- Who won what, when. season is "2003-04", or a year for the Olympics and the Hall of Fame; end_year is the year it is known by.
CREATE TABLE player_awards (
    player_id INTEGER NOT NULL,
    award TEXT NOT NULL,
    season TEXT NOT NULL,
    end_year INTEGER NOT NULL,
    team_no INTEGER,
    team TEXT NOT NULL,
    times INTEGER NOT NULL,
    PRIMARY KEY (player_id, award, season)
) WITHOUT ROWID;
CREATE INDEX ix_player_awards_award ON player_awards(award, end_year);

-- When NBA.com was last asked about a player, who may have no awards at all.
CREATE TABLE award_checks (player_id INTEGER PRIMARY KEY, fetched_at TEXT NOT NULL);

-- Every pick since 1947. overall is null where nobody recorded it.
CREATE TABLE draft_picks (
    player_id INTEGER NOT NULL,
    name TEXT NOT NULL,
    year INTEGER NOT NULL,
    round INTEGER,
    pick INTEGER,
    overall INTEGER,
    team_id INTEGER NOT NULL,
    team TEXT NOT NULL,
    origin TEXT NOT NULL
);
CREATE INDEX ix_draft_picks_player ON draft_picks(player_id);
CREATE INDEX ix_draft_picks_year ON draft_picks(year, overall);
