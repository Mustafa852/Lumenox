CREATE TABLE IF NOT EXISTS counts (
  week TEXT NOT NULL,
  name TEXT NOT NULL,
  value TEXT NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (week, name, value)
);

-- How many reports came in on a day, for the daily limit. Nothing else is known about a day.
CREATE TABLE IF NOT EXISTS days (
  day TEXT PRIMARY KEY,
  count INTEGER NOT NULL
);
