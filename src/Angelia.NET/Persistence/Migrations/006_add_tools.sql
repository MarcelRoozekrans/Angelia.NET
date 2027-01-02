-- What the session needs next to Angelia, as the hub named it in tools, one name on each line. The agent checks that before
-- it starts the session. A name holds no control character, so no line break either.
ALTER TABLE sessions ADD COLUMN tools text NOT NULL DEFAULT '';
