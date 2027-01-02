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

-- What people wrote under "Tell us what you think", until 90 days have passed. Nothing says who it was, except what
-- somebody wrote under "contact".
CREATE TABLE IF NOT EXISTS messages (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  time TEXT NOT NULL,
  kind TEXT NOT NULL,
  text TEXT NOT NULL,
  contact TEXT NOT NULL,
  computer TEXT NOT NULL,
  crashes TEXT NOT NULL,
  sent INTEGER NOT NULL DEFAULT 0,
  tries INTEGER NOT NULL DEFAULT 0
);

CREATE INDEX IF NOT EXISTS messages_time ON messages (time);

-- Against floods: how many messages one connection sent today. The fingerprint cannot be compared with another day.
CREATE TABLE IF NOT EXISTS senders (
  day TEXT NOT NULL,
  sender TEXT NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (day, sender)
);

CREATE TABLE IF NOT EXISTS salts (
  day TEXT PRIMARY KEY,
  salt TEXT NOT NULL
);
