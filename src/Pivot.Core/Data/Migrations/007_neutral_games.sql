-- Games on neutral courts were left out of the game logs (NBA.com names no home team for them), while their players'
-- lines were stored. Fetch the seasons that have such games again, once.
DELETE FROM sync_state
WHERE season_type IN ('Regular Season', 'Playoffs', 'NBA Cup', 'Schedule')
  AND season IN (
    SELECT DISTINCT y || '-' || printf('%02d', (y + 1) % 100)
    FROM (
        SELECT CASE WHEN CAST(substr(p.game_id, 4, 2) AS INTEGER) >= 90 THEN 1900 ELSE 2000 END
               + CAST(substr(p.game_id, 4, 2) AS INTEGER) AS y
        FROM (SELECT DISTINCT game_id FROM player_game_lines) p
        LEFT JOIN games g ON g.game_id = p.game_id
        WHERE g.home_pts IS NULL
    )
  );
