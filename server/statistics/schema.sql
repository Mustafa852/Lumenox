CREATE TABLE IF NOT EXISTS counts (
  week TEXT NOT NULL,
  name TEXT NOT NULL,
  value TEXT NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (week, name, value)
);
