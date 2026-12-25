-- Each player's (team's) quarters 1 to 4 in a game, and 5 for all overtimes together, from 1996-97 on. Only seasons somebody searched
-- are here. A quarter the player sat out is NULL. Side by side, halves are quickly added up and it all takes little room.
CREATE TABLE player_quarters (
    game_id TEXT NOT NULL,
    player_id INTEGER NOT NULL,
    team_id INTEGER NOT NULL,
    sec1 INTEGER, pts1 INTEGER, reb1 INTEGER, oreb1 INTEGER, dreb1 INTEGER, ast1 INTEGER, stl1 INTEGER, blk1 INTEGER, tov1 INTEGER, pf1 INTEGER, fgm1 INTEGER, fga1 INTEGER, fg3m1 INTEGER, fg3a1 INTEGER, ftm1 INTEGER, fta1 INTEGER, plus_minus1 INTEGER,
    sec2 INTEGER, pts2 INTEGER, reb2 INTEGER, oreb2 INTEGER, dreb2 INTEGER, ast2 INTEGER, stl2 INTEGER, blk2 INTEGER, tov2 INTEGER, pf2 INTEGER, fgm2 INTEGER, fga2 INTEGER, fg3m2 INTEGER, fg3a2 INTEGER, ftm2 INTEGER, fta2 INTEGER, plus_minus2 INTEGER,
    sec3 INTEGER, pts3 INTEGER, reb3 INTEGER, oreb3 INTEGER, dreb3 INTEGER, ast3 INTEGER, stl3 INTEGER, blk3 INTEGER, tov3 INTEGER, pf3 INTEGER, fgm3 INTEGER, fga3 INTEGER, fg3m3 INTEGER, fg3a3 INTEGER, ftm3 INTEGER, fta3 INTEGER, plus_minus3 INTEGER,
    sec4 INTEGER, pts4 INTEGER, reb4 INTEGER, oreb4 INTEGER, dreb4 INTEGER, ast4 INTEGER, stl4 INTEGER, blk4 INTEGER, tov4 INTEGER, pf4 INTEGER, fgm4 INTEGER, fga4 INTEGER, fg3m4 INTEGER, fg3a4 INTEGER, ftm4 INTEGER, fta4 INTEGER, plus_minus4 INTEGER,
    sec5 INTEGER, pts5 INTEGER, reb5 INTEGER, oreb5 INTEGER, dreb5 INTEGER, ast5 INTEGER, stl5 INTEGER, blk5 INTEGER, tov5 INTEGER, pf5 INTEGER, fgm5 INTEGER, fga5 INTEGER, fg3m5 INTEGER, fg3a5 INTEGER, ftm5 INTEGER, fta5 INTEGER, plus_minus5 INTEGER,
    PRIMARY KEY (game_id, player_id)
) WITHOUT ROWID;

CREATE TABLE team_quarters (
    game_id TEXT NOT NULL,
    team_id INTEGER NOT NULL,
    pts1 INTEGER, reb1 INTEGER, oreb1 INTEGER, dreb1 INTEGER, ast1 INTEGER, stl1 INTEGER, blk1 INTEGER, tov1 INTEGER, pf1 INTEGER, fgm1 INTEGER, fga1 INTEGER, fg3m1 INTEGER, fg3a1 INTEGER, ftm1 INTEGER, fta1 INTEGER, plus_minus1 INTEGER,
    pts2 INTEGER, reb2 INTEGER, oreb2 INTEGER, dreb2 INTEGER, ast2 INTEGER, stl2 INTEGER, blk2 INTEGER, tov2 INTEGER, pf2 INTEGER, fgm2 INTEGER, fga2 INTEGER, fg3m2 INTEGER, fg3a2 INTEGER, ftm2 INTEGER, fta2 INTEGER, plus_minus2 INTEGER,
    pts3 INTEGER, reb3 INTEGER, oreb3 INTEGER, dreb3 INTEGER, ast3 INTEGER, stl3 INTEGER, blk3 INTEGER, tov3 INTEGER, pf3 INTEGER, fgm3 INTEGER, fga3 INTEGER, fg3m3 INTEGER, fg3a3 INTEGER, ftm3 INTEGER, fta3 INTEGER, plus_minus3 INTEGER,
    pts4 INTEGER, reb4 INTEGER, oreb4 INTEGER, dreb4 INTEGER, ast4 INTEGER, stl4 INTEGER, blk4 INTEGER, tov4 INTEGER, pf4 INTEGER, fgm4 INTEGER, fga4 INTEGER, fg3m4 INTEGER, fg3a4 INTEGER, ftm4 INTEGER, fta4 INTEGER, plus_minus4 INTEGER,
    pts5 INTEGER, reb5 INTEGER, oreb5 INTEGER, dreb5 INTEGER, ast5 INTEGER, stl5 INTEGER, blk5 INTEGER, tov5 INTEGER, pf5 INTEGER, fgm5 INTEGER, fga5 INTEGER, fg3m5 INTEGER, fg3a5 INTEGER, ftm5 INTEGER, fta5 INTEGER, plus_minus5 INTEGER,
    PRIMARY KEY (game_id, team_id)
) WITHOUT ROWID;
