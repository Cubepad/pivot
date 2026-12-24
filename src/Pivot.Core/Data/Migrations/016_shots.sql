-- Shots as NBA.com lists them, fetched when a chart is opened. shots is how many data holds, to see when it is out of date.
CREATE TABLE player_shots (
    player_id INTEGER NOT NULL,
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    fetched_at TEXT NOT NULL,
    shots INTEGER NOT NULL,
    data BLOB NOT NULL,
    PRIMARY KEY (player_id, season, season_type)
) WITHOUT ROWID;

CREATE TABLE game_shots (
    game_id TEXT PRIMARY KEY,
    fetched_at TEXT NOT NULL,
    shots INTEGER NOT NULL,
    data BLOB NOT NULL
) WITHOUT ROWID;

-- The whole league's shooting from each zone, which comes along with any player's shots.
CREATE TABLE zone_averages (
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    zone INTEGER NOT NULL,
    made INTEGER NOT NULL,
    tried INTEGER NOT NULL,
    PRIMARY KEY (season, season_type, zone)
) WITHOUT ROWID;
