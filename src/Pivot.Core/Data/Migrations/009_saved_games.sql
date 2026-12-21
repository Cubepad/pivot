CREATE TABLE saved_games (
    game_id TEXT PRIMARY KEY,
    saved_at TEXT NOT NULL
);
CREATE TABLE saved_performances (
    game_id TEXT NOT NULL,
    player_id INTEGER NOT NULL,
    saved_at TEXT NOT NULL,
    PRIMARY KEY (game_id, player_id)
);
