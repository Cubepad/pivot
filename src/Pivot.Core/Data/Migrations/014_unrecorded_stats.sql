-- Seasons before 1996-97: a stat nobody recorded is NULL, never 0. SQLite can't drop NOT NULL from a column, so both line
-- tables are written again, in the same order. Points, field goals and free throws made are known for every game.
CREATE TABLE player_game_lines_new (
    game_id TEXT NOT NULL,
    player_id INTEGER NOT NULL,
    team_id INTEGER NOT NULL,
    min REAL,
    pts INTEGER NOT NULL,
    reb INTEGER, oreb INTEGER, dreb INTEGER, ast INTEGER, stl INTEGER, blk INTEGER, tov INTEGER, pf INTEGER,
    fgm INTEGER NOT NULL, fga INTEGER, fg3m INTEGER, fg3a INTEGER, ftm INTEGER NOT NULL, fta INTEGER,
    plus_minus INTEGER,
    score REAL, -- the performance score, worked out when a game or its season's weights change; not known without one
    PRIMARY KEY (game_id, player_id)
);
INSERT INTO player_game_lines_new SELECT game_id, player_id, team_id, min, pts, reb, oreb, dreb, ast, stl, blk, tov, pf,
    fgm, fga, fg3m, fg3a, ftm, fta, plus_minus, NULL FROM player_game_lines ORDER BY rowid;
DROP TABLE player_game_lines;
ALTER TABLE player_game_lines_new RENAME TO player_game_lines;
CREATE INDEX ix_player_game_lines_player ON player_game_lines(player_id);

CREATE TABLE team_game_lines_new (
    game_id TEXT NOT NULL,
    team_id INTEGER NOT NULL,
    is_home INTEGER NOT NULL,
    won INTEGER NOT NULL,
    pts INTEGER NOT NULL,
    reb INTEGER, oreb INTEGER, dreb INTEGER, ast INTEGER, stl INTEGER, blk INTEGER, tov INTEGER, pf INTEGER,
    fgm INTEGER NOT NULL, fga INTEGER, fg3m INTEGER, fg3a INTEGER, ftm INTEGER NOT NULL, fta INTEGER,
    plus_minus INTEGER,
    PRIMARY KEY (game_id, team_id)
);
INSERT INTO team_game_lines_new SELECT game_id, team_id, is_home, won, pts, reb, oreb, dreb, ast, stl, blk, tov, pf,
    fgm, fga, fg3m, fg3a, ftm, fta, plus_minus FROM team_game_lines ORDER BY rowid;
DROP TABLE team_game_lines;
ALTER TABLE team_game_lines_new RENAME TO team_game_lines;
CREATE INDEX ix_team_game_lines_team ON team_game_lines(team_id);

-- What the official season totals have beyond the game logs, for stats some of a player's games lack. value and made are
-- the totals of those games, and games how many they are. For a rate (FG%) value holds the tries and made the makes.
CREATE TABLE season_gaps (
    player_id INTEGER NOT NULL,
    season TEXT NOT NULL,
    season_type TEXT NOT NULL,
    team_id INTEGER NOT NULL,
    stat TEXT NOT NULL,
    games INTEGER NOT NULL,
    value REAL NOT NULL,
    made REAL NOT NULL DEFAULT 0,
    PRIMARY KEY (player_id, season, season_type, stat)
) WITHOUT ROWID;
