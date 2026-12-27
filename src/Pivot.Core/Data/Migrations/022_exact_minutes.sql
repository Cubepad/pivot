-- The performance score depends on the minutes, and the game logs round them. Filled in by the update.
-- Every score is worked out again after this step.
ALTER TABLE player_game_lines ADD COLUMN seconds INTEGER;
