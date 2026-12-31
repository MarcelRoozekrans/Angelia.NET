# Angelia.NET: let the inbox hook read one inbox with its own key

Status: agreed (Marcel, 2026-12-31). Written 2026-12-31 from https://github.com/MarcelRoozekrans/Angelia.NET/issues/47. Marcel decided on 2026-12-31 that the keys are managed in the server configuration, that the hook stops accepting the shared secret, and that a server with only inbox keys refuses to start.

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

* It can call `inbox` for the subject and name of its own entry. Any other name is a tool error, and so is passing `subject`, as it is for an access token.
* Every other tool is a tool error. The check denies by default, so a tool added later is closed to keys until someone opens it.

### The hook

* The hook reads the key from a new variable, `ANGELIA_INBOX_KEY`, and does not send `subject`. It no longer reads `ANGELIA_SECRET` or `ANGELIA_SUBJECT`. This is a breaking change: each machine that runs the hook needs a key before the hook is updated there.
* The line that asks the session to acknowledge keeps saying which inbox it is about. With a key that is always the inbox of the signed-in user.

## Scope

**In**

* Keys in the server configuration, each limited to `inbox` on one inbox.
* The hook using such a key.
* `docs/hosting.md`: how to make, add, replace and revoke a key.
* The hook test, `AGENTS.md` and `CLAUDE.md` updated for the key.

**Out**

* Creating or revoking keys through a tool, an API or a command line.
* Keys for other tools or for channels.
* Expiry dates on keys.
* Removing the shared secret from the server. Scripts and the smoke test still use it.

## Acceptance criteria

 1. A request with a configured key can call `inbox` for its own subject and name, and gets the same result as an access token for that subject.
 2. With a key, `inbox` for another name, or with a `subject` argument, returns a tool error and no messages.
 3. With a key, every tool except `inbox` returns a tool error and changes nothing. A test runs over the full tool list, so a new tool is covered without a new test.
 4. The server refuses to start when an entry has a hash that is not a SHA-256 value, or has no subject or no name. It also refuses to start when the same hash is listed twice, or when inbox keys are configured without OAuth and without the shared secret.
 5. A key that is not in the configuration gets 401, the same answer as any other invalid credential.
 6. Keys are compared by hash in constant time, and no key appears in a log, a trace or an error response.
 7. The access token and the shared secret work as before.
 8. The hook with `ANGELIA_INBOX_KEY` prints the unacknowledged messages of its inbox. When something goes wrong it still prints at most one line and exits 0, and it never prints the key. With only `ANGELIA_SECRET` set, it makes no call and prints one line that asks for a key.
 9. The server still builds as Native AOT with no AOT or trimming warnings.
10. After the deploy, by hand: a message sent from a claude.ai session shows up at the next prompt of a local Claude Code session whose environment holds a key and not the shared secret.

## Open questions

None. Both were decided by Marcel on 2026-12-31: the hook stops accepting the shared secret, because otherwise a session can keep holding the full credential; and a server with only inbox keys refuses to start, because a key can only read, so nobody could send or acknowledge.

## Tasks

* Milestone: [v0.4: the inbox hook reads one inbox with its own key](https://github.com/MarcelRoozekrans/Angelia.NET/milestone/4)
* [#47](https://github.com/MarcelRoozekrans/Angelia.NET/issues/47) Accept inbox keys that can only read one inbox (criteria 1 to 7, 9)
* [#51](https://github.com/MarcelRoozekrans/Angelia.NET/issues/51) Let the inbox hook use an inbox key instead of the shared secret (criterion 8)
* [#52](https://github.com/MarcelRoozekrans/Angelia.NET/issues/52) Document how to make, add, replace and revoke an inbox key

Criterion 10 is checked by hand after the deploy; the steps are in the milestone.
