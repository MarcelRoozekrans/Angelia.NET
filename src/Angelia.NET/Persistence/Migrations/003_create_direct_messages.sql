-- Direct messages to an inbox, the pair (recipient_sub, recipient). recipient_sub is the token
-- subject the inbox belongs to, or null for the secret scope. The id comes from its own sequence,
-- and SendGate keeps the commit order equal to the id order, so inbox_cursors.acked_id can never
-- pass a message that has not committed yet. sender_sub is the verified author, as in messages.
CREATE TABLE direct_messages (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  recipient_sub text NULL,
  recipient text NOT NULL,
  sender text NOT NULL,
  sender_sub text NULL,
  body text NOT NULL,
  sent_at timestamptz NOT NULL DEFAULT now()
);

-- inbox and ack filter on the inbox and order or aggregate by id.
CREATE INDEX ix_direct_messages_inbox ON direct_messages (recipient_sub, recipient, id);

-- How far each inbox is acknowledged: every message with an id up to acked_id is handled. NULLS
-- NOT DISTINCT gives the secret scope, a null recipient_sub, one cursor per name as well.
CREATE TABLE inbox_cursors (
  recipient_sub text NULL,
  recipient text NOT NULL,
  acked_id bigint NOT NULL,
  UNIQUE NULLS NOT DISTINCT (recipient_sub, recipient)
);
