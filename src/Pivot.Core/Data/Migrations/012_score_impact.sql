-- Scores also count plus-minus and what the opponent scored, given how many possessions it had. Every row is worked out
-- again (PivotDb.Migrate).
DELETE FROM score_seasons;
ALTER TABLE score_seasons ADD COLUMN pm REAL NOT NULL DEFAULT 0;
ALTER TABLE score_seasons ADD COLUMN opp_poss REAL NOT NULL DEFAULT 0;
ALTER TABLE score_seasons ADD COLUMN opp_pts REAL NOT NULL DEFAULT 0;
