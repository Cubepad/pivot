-- "G", "F-C" and so on, from NBA.com's player index; "" until a sync has fetched it.
ALTER TABLE players ADD COLUMN position TEXT NOT NULL DEFAULT '';
