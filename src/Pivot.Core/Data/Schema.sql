CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL);

CREATE TABLE IF NOT EXISTS team_seasons (
    team_id INTEGER NOT NULL,
    season TEXT NOT NULL,
    city TEXT NOT NULL,
    name TEXT NOT NULL,
    abbreviation TEXT NOT NULL,
    PRIMARY KEY (team_id, season)
);

CREATE TABLE IF NOT EXISTS players (
    player_id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    from_year INTEGER NOT NULL,
    to_year INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS games (
    game_id TEXT PRIMARY KEY,
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    date TEXT NOT NULL,
    home_team_id INTEGER NOT NULL,
    away_team_id INTEGER NOT NULL,
    home_pts INTEGER,
    away_pts INTEGER
);

CREATE TABLE IF NOT EXISTS player_game_lines (
    game_id TEXT NOT NULL,
    player_id INTEGER NOT NULL,
    team_id INTEGER NOT NULL,
    min REAL NOT NULL,
    pts INTEGER NOT NULL,
    reb INTEGER NOT NULL,
    oreb INTEGER NOT NULL,
    dreb INTEGER NOT NULL,
    ast INTEGER NOT NULL,
    stl INTEGER NOT NULL,
    blk INTEGER NOT NULL,
    tov INTEGER NOT NULL,
    pf INTEGER NOT NULL,
    fgm INTEGER NOT NULL,
    fga INTEGER NOT NULL,
    fg3m INTEGER NOT NULL,
    fg3a INTEGER NOT NULL,
    ftm INTEGER NOT NULL,
    fta INTEGER NOT NULL,
    plus_minus INTEGER NOT NULL,
    PRIMARY KEY (game_id, player_id)
);

CREATE TABLE IF NOT EXISTS team_game_lines (
    game_id TEXT NOT NULL,
    team_id INTEGER NOT NULL,
    is_home INTEGER NOT NULL,
    won INTEGER NOT NULL,
    pts INTEGER NOT NULL,
    reb INTEGER NOT NULL,
    oreb INTEGER NOT NULL,
    dreb INTEGER NOT NULL,
    ast INTEGER NOT NULL,
    stl INTEGER NOT NULL,
    blk INTEGER NOT NULL,
    tov INTEGER NOT NULL,
    pf INTEGER NOT NULL,
    fgm INTEGER NOT NULL,
    fga INTEGER NOT NULL,
    fg3m INTEGER NOT NULL,
    fg3a INTEGER NOT NULL,
    ftm INTEGER NOT NULL,
    fta INTEGER NOT NULL,
    plus_minus INTEGER NOT NULL,
    PRIMARY KEY (game_id, team_id)
);

CREATE TABLE IF NOT EXISTS standings (
    season TEXT NOT NULL,
    team_id INTEGER NOT NULL,
    conference TEXT NOT NULL,
    conf_rank INTEGER NOT NULL,
    wins INTEGER NOT NULL,
    losses INTEGER NOT NULL,
    win_pct REAL NOT NULL,
    games_back REAL NOT NULL,
    home TEXT NOT NULL,
    road TEXT NOT NULL,
    last10 TEXT NOT NULL,
    streak TEXT NOT NULL,
    PRIMARY KEY (season, team_id)
);

CREATE TABLE IF NOT EXISTS sync_state (
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    completed_at TEXT,
    last_error TEXT,
    PRIMARY KEY (season, season_type)
);

CREATE TABLE IF NOT EXISTS pbp_cache (
    game_id TEXT PRIMARY KEY,
    json TEXT NOT NULL,
    fetched_at TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS ix_player_game_lines_player ON player_game_lines(player_id);
CREATE INDEX IF NOT EXISTS ix_team_game_lines_team ON team_game_lines(team_id);
CREATE INDEX IF NOT EXISTS ix_games_season_date ON games(season, date);
