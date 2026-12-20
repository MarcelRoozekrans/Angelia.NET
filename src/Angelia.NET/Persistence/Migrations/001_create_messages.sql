-- Every message of every channel. The id comes from one sequence for the whole server, so ids
-- increase across channels, and PostGate keeps the commit order equal to the id order.
CREATE TABLE messages (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  channel text NOT NULL,
  sender text NOT NULL,
  body text NOT NULL,
  posted_at timestamptz NOT NULL DEFAULT now()
);

-- read, wait and list_channels all filter on the channel and order or aggregate by id.
CREATE INDEX ix_messages_channel_id ON messages (channel, id);
