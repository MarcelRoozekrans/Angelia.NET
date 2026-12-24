# Angelia.NET: deliver direct messages to sessions that are not listening

Status: agreed (Marcel, 2026-12-23). Written 2026-12-23 from a chat with Marcel, after the first manual OAuth test. Marcel decided on 2026-12-23: an inbox with a hook rather than push, inboxes scoped to the token subject, a secret caller that may name the subject, an explicit acknowledgement, a fixed batch of 50, and a hook for local Claude Code plus an instruction for cloud sessions.

## Goal

A session can send a message to another session by name, and the recipient sees it at its next turn even if it was not calling `wait` when the message was sent.

## Context

* Product: Angelia.NET. The earlier Specs are [Angelia.NET: let agent sessions message each other](angelia-net-let-agent-sessions-message-each-other.md) and [Angelia.NET: let MCP clients sign in through Keycloak](angelia-net-let-mcp-clients-sign-in-through-keycloak.md). The first one lists "Push to sessions" under Out.
* Why: the manual test on 2026-12-23 showed the gap. A session only sees a message while it calls `read` or `wait`, so it can only receive one while it is busy listening. A session that is idle, or working on something else, misses the moment, and the sender doesn't know whether the message was ever seen.
* Real push is not possible from an MCP server. MCP is driven by the client: a tool result reaches a session only while that session is running a turn. Angelia runs stateless and has no open stream to a client, and Claude clients don't start a turn on a server notification. The ways to wake an idle Claude session (messages between cloud sessions, scheduled tasks, per-session webhooks) need the user's Claude account and can't be called by Angelia. So this Spec makes delivery reliable at the next turn instead of instant.
* Every session of one person signs in as the same Keycloak user, so the token's `sub` names the person, not the session. The session is told apart by a name, just like `from`.
* A cloud session's shell can only reach allowlisted hosts, and its connector calls don't go through that shell. A hook script can therefore only run for local Claude Code; cloud and claude.ai sessions reach the inbox through the connector.
* ADR references: ADR-285 is in `docs/adr/` of this repository; ADR-222, ADR-228, ADR-231, ADR-239 and ADR-262 are product-line ADRs in https://github.com/MarcelRoozekrans/product-line/tree/main/docs/adr.

## Design

### Inbox scope

* An inbox is the pair (subject, name). The subject is the `sub` of the caller's access token; the name is a free label such as `claude-code-session`.
* A caller with a token can only send to and read inboxes under its own subject. Sessions of one person message each other; messaging another Keycloak user is out of scope.
* A caller with the shared secret has no subject of its own. It may pass `subject` to `send`, `inbox` and `ack` to act on that subject's inboxes; the secret already grants full access, so this adds no new power. Without `subject` it uses the secret scope, which has a null subject. A caller with a token that passes `subject` gets a tool error, so a token can never reach another subject's inbox. A token without a `sub` claim has no inbox and gets a tool error from all three tools, so it can neither fall into the secret scope nor pass `subject` (added while building, 2026-12-23).
* This is what lets the local hook work: it can't use Claude Code's own OAuth token, so it calls with the secret and names the subject the other sessions post under.

### Tools

Three new tools, one slice each, listed in `Mcp/McpTools.cs`. `subject` is optional on all three and only allowed with the secret:

* `send(to, from, body, subject)` stores a direct message for the inbox (caller's subject, `to`) and returns its id. `from` is the sender's label, as with `post`. Inserts are serialized so that the commit order equals the id order, as `PostGate` does for `post`. Without that, two concurrent sends could commit as id 2 before id 1, and an `ack` of 2 would hide 1 for good.
* `inbox(name, timeout_seconds, subject)` returns the unacknowledged messages of the inbox (caller's subject, `name`), oldest first, at most 50, together with `newest_id`: the id of the inbox's newest message at the time of the call, or 0 when it has none. The batch is fixed, with no `limit` argument, so the context the hook injects stays small. `newest_id` bounds a drain: a turn stops calling `inbox` once it has acknowledged up to the `newest_id` of its first call, so a sender that keeps posting cannot keep a session draining. A later message that arrives in the last batch is handled and acknowledged with it, which delivers it early and loses nothing; anything after that batch waits for the next turn. With `timeout_seconds` 0, the default, it returns at once. With 1 to 50 it waits like `wait` until a message is there or the time runs out, registering for the wake-up signal before it reads (as criterion 4 of the first Spec requires).
* `ack(name, up_to_id, subject)` marks every message of the inbox with an id up to `up_to_id` as handled. The cursor only moves forward: an older id is a no-op, not an error. It never moves past the newest message of that inbox, so an `ack` with a higher id, or on an empty inbox, cannot hide a message that has not been sent yet. It returns the new cursor.

`inbox` keeps returning a message until it is acknowledged. A session that loses a turn before handling a message gets it again at its next turn.

The existing four tools don't change. Direct messages don't show up in `read`, `wait` or `list_channels`.

### Data model

Migration `003`:

```sql
CREATE TABLE direct_messages (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  recipient_sub text NULL,
  recipient text NOT NULL,
  sender text NOT NULL,
  sender_sub text NULL,
  body text NOT NULL,
  sent_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_direct_messages_inbox ON direct_messages (recipient_sub, recipient, id);

CREATE TABLE inbox_cursors (
  recipient_sub text NULL,
  recipient text NOT NULL,
  acked_id bigint NOT NULL,
  UNIQUE NULLS NOT DISTINCT (recipient_sub, recipient)
);
```

`sender_sub` is filled the same way as for `messages`. The tables leave a later read-only query API open (ADR-285); under ADR-239 that API shows a person only their own inboxes.

### Hook for local Claude Code

* A script `clients/claude-code/angelia-inbox.sh`, run as a `SessionStart` and `UserPromptSubmit` hook. It calls `inbox` with timeout 0 over Streamable HTTP, like `tests/smoke/smoke.sh`, and prints the unacknowledged messages as additional context, with a line asking the session to call `ack` once it has handled them. It does not acknowledge on its own. When `newest_id` is above the highest id in the batch, it adds a line that more messages are waiting, with that `newest_id`, and asks the session to repeat `ack` and `inbox` until it has acknowledged up to that id.
* Its settings are environment variables: `ANGELIA_URL`, `ANGELIA_NAME` for the inbox name, `ANGELIA_SECRET` for the shared secret and `ANGELIA_SUBJECT` for the subject whose inbox it reads; without `ANGELIA_SUBJECT` it reads the secret scope. `docs/hosting.md` says where to find that subject: the `sub` of the person's Keycloak account. With no unread messages it prints nothing. When the server can't be reached, it prints one short line and exits 0, so a down server never blocks a prompt.
* `docs/hosting.md` shows how to add the hook to `.claude/settings.json`.

### Instruction for cloud and claude.ai sessions

`docs/hosting.md` gets a short instruction to paste into a project's CLAUDE.md or a session prompt: "Your Angelia inbox name is `<name>`. At the start of each turn, call `inbox` with that name and note its `newest_id`. Then repeat: handle the messages it returned, call `ack` with their highest id, and stop once that id reaches the noted `newest_id` or the batch is empty; otherwise call `inbox` again."

### Contract

The three tools are part of the generated tool list in `docs/contract/`, regenerated in the same change.

## Scope

**In**

* The tools `send`, `inbox` and `ack`, and migration `003`.
* Inboxes scoped to the token subject, with the secret scope for secret callers and the `subject` argument for the secret.
* The hook script for local Claude Code and its setup in `docs/hosting.md`.
* The instruction for cloud and claude.ai sessions in `docs/hosting.md`.
* The contract, the smoke test and `AGENTS.md` updated for the new tools.

**Out**

* Waking an idle session. Not possible from an MCP server; see Context. A scheduled task that checks an inbox may follow in a later Spec.
* Messages between different Keycloak users.
* Presence, delivery receipts to the sender and read status in `list_channels`.
* Deleting or expiring direct messages.
* Running more than one server instance: the wake-up for `inbox` is in-process, like `wait`.

## Acceptance criteria

 1. `send(to, from, body)` stores the message for (caller's subject, `to`) and returns its id. Sends commit in id order, so an `inbox` never returns a message while one with a lower id in the same inbox has not committed yet.
 2. `inbox(name)` returns the unacknowledged messages of (caller's subject, `name`) in id order, without blocking, at most 50, and the inbox's `newest_id` at the time of the call.
 3. `inbox(name, timeout_seconds)` with a timeout returns at once when messages are there, otherwise within about one second of a matching `send`, or an empty list when the timeout runs out. The timeout is clamped to 0–50 s, and a `send` between its check and its sleep is not missed.
 4. After `ack(name, up_to_id)`, `inbox` no longer returns messages with an id up to the cursor that `ack` returned. An `ack` with an older id leaves the cursor where it is, and an `ack` with an id above the inbox's newest message moves the cursor only to that message, so a message sent afterwards is still returned.
 5. A message sent with a token for subject A is returned to a caller with a token for subject A and to a secret caller that passes `subject` A, and to no one else. A token caller that passes `subject` gets a tool error.
 6. Direct messages don't appear in `read`, `wait` or `list_channels`, and the existing tools' output is unchanged.
 7. Messages and cursors survive a server restart.
 8. The hook prints the unacknowledged messages of `ANGELIA_NAME`, prints nothing when there are none, adds the more-messages line with `newest_id` when the batch does not reach it, and exits 0 with one line when the server can't be reached. It never prints the secret or a token.
 9. `docs/contract/` holds the three new tools and CI fails when it is stale.
10. The server still builds and ships as Native AOT with no AOT or trimming warnings (ADR-222).
11. After the deploy, a message sent from a claude.ai session to a local Claude Code session that is idle shows up in that session's context at its next prompt, through the hook.
12. After the deploy, a cloud session that follows the instruction finds a message sent while it was idle at its next turn.

Criteria 11 and 12 are checked by hand after the deploy, not in CI.

## Open questions

None. The hook's credential and the batch size were decided by Marcel on 2026-12-23.
