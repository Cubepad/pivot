-- What each box score number is worth in a season's performance scores. See PerformanceScore.
CREATE TABLE score_seasons (
    season TEXT PRIMARY KEY,
    min REAL NOT NULL, pts REAL NOT NULL, oreb REAL NOT NULL, dreb REAL NOT NULL, ast REAL NOT NULL, stl REAL NOT NULL,
    blk REAL NOT NULL, tov REAL NOT NULL, pf REAL NOT NULL, fgm REAL NOT NULL, fga REAL NOT NULL, fta REAL NOT NULL
);
