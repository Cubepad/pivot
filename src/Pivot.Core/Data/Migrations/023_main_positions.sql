-- One of "G", "F" and "C": what a player mostly is, where NBA.com lists some at two. "" until a sync has worked it out, which it now does again.
ALTER TABLE players ADD COLUMN main_position TEXT NOT NULL DEFAULT '';
DELETE FROM sync_state WHERE season_type = 'Positions';
