# Angelia.NET: let the inbox hook read one inbox with its own key

Status: agreed (Marcel, 2026-12-31). Written 2026-12-31 from https://github.com/MarcelRoozekrans/Angelia.NET/issues/47. Marcel decided on 2026-12-31 that the keys are managed in the server configuration, that the hook stops accepting the shared secret, that a server with only inbox keys refuses to start, and that the server checks the subject the hook sends against the key.

## Goal

The inbox hook reads its session's inbox with a key that can do nothing else, so a leaked hook key exposes one inbox instead of all of Angelia.NET.

## Context

* Product: Angelia.NET. This Spec builds on [Angelia.NET: deliver direct messages to sessions that are not listening](angelia-net-deliver-direct-messages-to-sessions-that-are-not-listening.md), which added the hook `clients/claude-code/angelia-inbox.sh`.
* Why: the hook cannot use Claude Code's own sign-in, so it sends the shared secret. Every session that runs the hook therefore holds a credential that can post on every channel and read, send to and acknowledge every inbox.
* The hook only calls `inbox`. The session acknowledges through its own signed-in connection, so the key does not need `ack`.
* In the code of 0.3.1, `AccessGate` lets a request with the secret through without a user, and `ToolCaller.From` reads a missing user as the secret. A key must therefore be marked as a caller of its own kind. If it is not, it gets the full rights of the secret.
* ADR references: ADR-222 (Native AOT), ADR-230 (no secrets in storage), ADR-231 (security boundaries fail closed) and ADR-262 (the generated contract) are product-line ADRs in https://github.com/MarcelRoozekrans/product-line/tree/main/docs/adr.

### Options considered

| Option | Why not, or why |
|---|---|
| Server configuration | Chosen. No new tools or tables. The cost is a config change and a redeploy for each key that is added or revoked. |
| Keys issued by Angelia.NET, stored hashed in PostgreSQL | Needs new tools or a command line and a migration. |
| A Keycloak client per hook | The client's token carries its own `sub`, not the person's, so a mapping to the inbox is still needed. |
| A key derived from the shared secret | One key can only be revoked by rotating the secret for every client. |

## Design

### The key

* A key is a long random value that a person generates, for example with `openssl rand -hex 32`. The hook sends it as `Authorization: Bearer <key>`.
* The server configuration holds a list, `Angelia:InboxKeys`. Each entry has the SHA-256 hash of the key, the subject and the inbox name. The key itself is never in the configuration.
* An inbox can have more than one key, so a key can be replaced without a gap.
* A key is revoked by removing its entry and restarting the server.

### What a key can do

* It can call `inbox` for the subject and name of its own entry. It may pass `subject`, but only the subject of its own entry: any other subject or name is a tool error. Without `subject`, the subject of the entry is used.
* Every other tool is a tool error. The check denies by default, so a tool added later is closed to keys until someone opens it.

### The hook

* The hook reads the key from a new variable, `ANGELIA_INBOX_KEY`, and no longer reads `ANGELIA_SECRET`. `ANGELIA_SUBJECT` is now required, and the hook sends it as `subject`. A subject that does not match the key therefore fails, and the hook shows no messages and no acknowledge line. This is a breaking change: each machine that runs the hook needs a key before the hook is updated there.
* The line that asks the session to acknowledge names that subject, as it does today. The session's own connection can differ from the key: signed in as that user, it leaves `subject` out; with the shared secret, it passes `subject`; signed in as someone else, it does not acknowledge. Otherwise `ack` would move the cursor of another inbox and hide messages nobody saw.

### Moving from the secret scope

A hook that runs without `ANGELIA_SUBJECT` today reads the shared secret's own inbox, which has no subject. No key can read that inbox, because every key has a subject. Before such a hook is updated:

* the messages still waiting in that inbox are read and acknowledged over a connection that uses the shared secret;
* senders that use the shared secret pass `subject` from then on, so their messages reach the inbox the key reads.

## Scope

**In**

* Keys in the server configuration, each limited to `inbox` on one inbox.
* The hook using such a key.
* `docs/hosting.md`: how to make, add, replace and revoke a key, and how to move a hook from the secret scope.
* The hook test, `AGENTS.md` and `CLAUDE.md` updated for the key.

**Out**

* Creating or revoking keys through a tool, an API or a command line.
* Keys for other tools or for channels.
* Expiry dates on keys.
* Keys for the secret scope, the inboxes without a subject.
* Removing the shared secret from the server. Scripts and the smoke test still use it.

## Acceptance criteria

 1. A request with a configured key can call `inbox` for its own subject and name, and gets the same result as an access token for that subject.
 2. With a key, `inbox` for another name or another subject returns a tool error and no messages. With the subject of its own entry, or without `subject`, it works.
 3. With a key, every tool except `inbox` returns a tool error and changes nothing. A test runs over the full tool list, so a new tool is covered without a new test.
 4. The server refuses to start when an entry has a hash that is not a SHA-256 value, or has no subject or no name. It also refuses to start when the same hash is listed twice, or when inbox keys are configured without OAuth and without the shared secret. It also refuses to start when a hash is that of the shared secret, because that key would have all of the secret's rights.
 5. A key that is not in the configuration gets 401, the same answer as any other invalid credential.
 6. Keys are compared by hash in constant time, and no key appears in a log, a trace or an error response.
 7. The access token and the shared secret work as before.
 8. The hook with `ANGELIA_INBOX_KEY` and `ANGELIA_SUBJECT` prints the unacknowledged messages of its inbox, and an acknowledge line that names the subject and says when to pass it. With a subject that does not match the key, it prints one line and no messages. When something goes wrong it still prints at most one line and exits 0, and it never prints the key. Without a key or without a subject, it makes no call and prints one line that names what is missing.
 9. The server still builds as Native AOT with no AOT or trimming warnings.
10. After the deploy, by hand: a message sent from a claude.ai session shows up at the next prompt of a local Claude Code session whose environment holds a key and not the shared secret.

## Open questions

None. Decided by Marcel on 2026-12-31: the hook stops accepting the shared secret, because otherwise a session can keep holding the full credential; a server with only inbox keys refuses to start, because a key can only read, so nobody could send or acknowledge; and the server checks the subject the hook sends against the key, because a wrong subject in the hook's settings would otherwise lead to an `ack` on the wrong inbox.

## Tasks

* Milestone: [v0.4: the inbox hook reads one inbox with its own key](https://github.com/MarcelRoozekrans/Angelia.NET/milestone/4)
* [#47](https://github.com/MarcelRoozekrans/Angelia.NET/issues/47) Accept inbox keys that can only read one inbox (criteria 1 to 7, 9)
* [#51](https://github.com/MarcelRoozekrans/Angelia.NET/issues/51) Let the inbox hook use an inbox key instead of the shared secret (criterion 8)
* [#52](https://github.com/MarcelRoozekrans/Angelia.NET/issues/52) Document how to make, add, replace and revoke an inbox key

Criterion 10 is checked by hand after the deploy; the steps are in the milestone.
