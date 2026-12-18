CREATE TABLE IF NOT EXISTS player_bios (
    player_id INTEGER PRIMARY KEY,
    birth_date TEXT,
    position TEXT NOT NULL,
    height TEXT NOT NULL,
    weight TEXT NOT NULL,
    college TEXT NOT NULL,
    country TEXT NOT NULL,
    draft_year INTEGER,
    draft_round INTEGER,
    draft_number INTEGER,
    fetched_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS settings (
    key TEXT PRIMARY KEY,
    value TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS saved_comparisons (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    player_ids TEXT NOT NULL,
    mode TEXT NOT NULL,
    created_at TEXT NOT NULL
);
