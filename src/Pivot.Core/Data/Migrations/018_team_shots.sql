-- A team's shots in a season, kept like a player's.
CREATE TABLE team_shots (
    team_id INTEGER NOT NULL,
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    fetched_at TEXT NOT NULL,
    shots INTEGER NOT NULL,
    data BLOB NOT NULL,
    PRIMARY KEY (team_id, season, season_type)
) WITHOUT ROWID;
