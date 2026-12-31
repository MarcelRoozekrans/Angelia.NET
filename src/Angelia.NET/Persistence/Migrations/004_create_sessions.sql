-- The Claude Code sessions that a hub asked a machine to start. A row is made when the request is accepted, and the
-- machine's agent reports the status from then on. owner_sub is the token subject that asked for it: only that subject
-- sees and stops the session. Exactly one of goal and prompt is set.
--
-- spawn_fetched_at and stop_fetched_at are set in the statement that hands the request to the agent, so a request is
-- handed over at most once, also when the agent reconnects or the server restarts.
--
-- unreported marks a failed session that the server gave up on because its agent said nothing for too long. It may run
-- all the same, so a stop still goes to the agent.
CREATE TABLE sessions (
  id text PRIMARY KEY,
  owner_sub text NOT NULL,
  machine text NOT NULL,
  folder text NOT NULL,
  name text NOT NULL,
  goal text NULL,
  prompt text NULL,
  channel text NOT NULL,
  status text NOT NULL CHECK (status IN ('starting', 'running', 'failed', 'stopped')),
  error text NULL,
  link text NULL,
  started_at timestamptz NOT NULL DEFAULT now(),
  spawn_fetched_at timestamptz NULL,
  reported_at timestamptz NULL,
  unreported boolean NOT NULL DEFAULT false,
  stop_requested_at timestamptz NULL,
  stop_fetched_at timestamptz NULL,
  CHECK ((goal IS NULL) <> (prompt IS NULL))
);

-- The agent's requests and the machine's maximum filter on the machine and the status, list_sessions on the owner.
CREATE INDEX ix_sessions_machine_status ON sessions (machine, status);
CREATE INDEX ix_sessions_owner_started ON sessions (owner_sub, started_at);
