CREATE TABLE IF NOT EXISTS game_starters (
    game_id TEXT NOT NULL,
    player_id INTEGER NOT NULL,
    team_id INTEGER NOT NULL,
    starter INTEGER NOT NULL,
    position TEXT NOT NULL,
    PRIMARY KEY (game_id, player_id)
);

CREATE TABLE IF NOT EXISTS game_details (
    game_id TEXT PRIMARY KEY,
    starters_fetched_at TEXT,
    flow_fetched_at TEXT,
    flow_unavailable INTEGER NOT NULL DEFAULT 0
);

CREATE INDEX IF NOT EXISTS ix_games_date ON games(date);
