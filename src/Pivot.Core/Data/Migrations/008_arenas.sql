ALTER TABLE games ADD COLUMN arena TEXT;
ALTER TABLE games ADD COLUMN arena_city TEXT;
-- The league schedules name each game's arena. Fetch every season's again, once.
DELETE FROM sync_state WHERE season_type = 'Schedule';
