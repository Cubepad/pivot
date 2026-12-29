-- Who is hurt this season, as ESPN lists it. Every fetch replaces all of it. returns is a day, or NULL when none is given.
-- player_id is 0 for somebody NBA.com has no games of, such as a rookie who was hurt before the season.
CREATE TABLE injuries (
    team_id INTEGER NOT NULL,
    name TEXT NOT NULL,
    player_id INTEGER NOT NULL,
    status TEXT NOT NULL,
    part TEXT NOT NULL,
    detail TEXT NOT NULL,
    side TEXT NOT NULL,
    returns TEXT,
    reported TEXT,
    PRIMARY KEY (team_id, name)
) WITHOUT ROWID;

-- NBA.com's figures for a whole season, which box scores don't have. Fetched when somebody first looks at them.
CREATE TABLE season_ratings (
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    player_id INTEGER NOT NULL,
    team_id INTEGER NOT NULL,
    games INTEGER NOT NULL,
    minutes REAL NOT NULL,
    usage REAL NOT NULL,
    off_rating REAL NOT NULL,
    def_rating REAL NOT NULL,
    PRIMARY KEY (season, season_type, player_id)
) WITHOUT ROWID;

-- Totals of the last five minutes and overtime while the teams were within five points.
CREATE TABLE season_clutch (
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    player_id INTEGER NOT NULL,
    team_id INTEGER NOT NULL,
    games INTEGER NOT NULL,
    wins INTEGER NOT NULL,
    minutes REAL NOT NULL,
    pts INTEGER NOT NULL,
    reb INTEGER NOT NULL,
    ast INTEGER NOT NULL,
    stl INTEGER NOT NULL,
    blk INTEGER NOT NULL,
    tov INTEGER NOT NULL,
    fgm INTEGER NOT NULL,
    fga INTEGER NOT NULL,
    fg3m INTEGER NOT NULL,
    fg3a INTEGER NOT NULL,
    ftm INTEGER NOT NULL,
    fta INTEGER NOT NULL,
    plus_minus INTEGER NOT NULL,
    PRIMARY KEY (season, season_type, player_id)
) WITHOUT ROWID;

-- Five players at once; players holds their ids in order, "1-2-3-4-5".
CREATE TABLE lineups (
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    team_id INTEGER NOT NULL,
    players TEXT NOT NULL,
    games INTEGER NOT NULL,
    minutes REAL NOT NULL,
    off_rating REAL NOT NULL,
    def_rating REAL NOT NULL,
    PRIMARY KEY (season, season_type, team_id, players)
) WITHOUT ROWID;

-- How a team does with a player on the court and with them off it.
CREATE TABLE on_off (
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    team_id INTEGER NOT NULL,
    player_id INTEGER NOT NULL,
    on_minutes REAL NOT NULL,
    on_off_rating REAL NOT NULL,
    on_def_rating REAL NOT NULL,
    off_minutes REAL NOT NULL,
    off_off_rating REAL NOT NULL,
    off_def_rating REAL NOT NULL,
    PRIMARY KEY (season, season_type, team_id, player_id)
) WITHOUT ROWID;

-- When each of the four above was fetched, and how many games the season (or the team) had finished then. team_id is 0 for the league's.
CREATE TABLE season_feeds (
    feed TEXT NOT NULL,
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    team_id INTEGER NOT NULL,
    fetched_at TEXT NOT NULL,
    games INTEGER NOT NULL,
    PRIMARY KEY (feed, season, season_type, team_id)
) WITHOUT ROWID;

-- Who was on the court when, in finished games whose page was opened. data is what RotationBlob writes.
CREATE TABLE game_rotations (
    game_id TEXT PRIMARY KEY,
    fetched_at TEXT NOT NULL,
    data BLOB NOT NULL
) WITHOUT ROWID;

-- The home team's chance of winning through a finished game. data is what WinChanceBlob writes; it and swing are NULL when ESPN has none.
CREATE TABLE game_win_chances (
    game_id TEXT PRIMARY KEY,
    fetched_at TEXT NOT NULL,
    swing REAL,
    data BLOB
) WITHOUT ROWID;

-- Every regular's averages in each regular season, worked out from the box scores to find the seasons most alike (SimilarSeasons).
-- A stat is NULL when most of the games don't have it. ts is above or below the league's that season.
CREATE TABLE season_averages (
    season TEXT NOT NULL,
    player_id INTEGER NOT NULL,
    games INTEGER NOT NULL,
    min REAL,
    pts REAL NOT NULL,
    reb REAL,
    ast REAL,
    stl REAL,
    blk REAL,
    fg3m REAL,
    ts REAL,
    rel_ts REAL,
    PRIMARY KEY (season, player_id)
) WITHOUT ROWID;

-- How many finished games a season had when its averages were worked out.
CREATE TABLE season_averages_state (
    season TEXT PRIMARY KEY,
    games INTEGER NOT NULL
) WITHOUT ROWID;
