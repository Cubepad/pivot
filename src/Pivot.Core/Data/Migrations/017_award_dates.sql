-- Which months or weeks an award given out often was for: "2004-11-01,2005-01-01".
ALTER TABLE player_awards ADD COLUMN dates TEXT NOT NULL DEFAULT '';

-- Asks again about the players who have such awards. They stay counted as known meanwhile.
UPDATE award_checks SET fetched_at = '2000-01-01T00:00:00.0000000Z'
WHERE player_id IN (SELECT player_id FROM player_awards WHERE award IN ('POTM', 'DPOTM', 'ROTM', 'POTW'));
