-- The play-by-play of finished games whose page was opened. data is what PlaysBlob writes.
CREATE TABLE game_plays (
    game_id TEXT PRIMARY KEY,
    fetched_at TEXT NOT NULL,
    data BLOB NOT NULL
) WITHOUT ROWID;
