# Angelia.NET: let a hub session hand tasks to worker sessions on remote machines

Status: agreed (Marcel, 2026-12-21; updated and agreed again on 2026-12-31). The update follows Keycloak sign-in and inbox keys, which were built in between, and adds sessions that start with `/goal` and run until the work is finished. "What changed on 2026-12-31" lists the differences.

Replaced in part by v0.6, [Angelia.NET: start a session only when nothing is left to ask](angelia-net-start-a-session-only-when-nothing-is-left-to-ask.md): the waiting message of a prompt session, and criterion 8 with it, are gone. No session waits for an answer, and one that cannot go on posts its result as blocked, with what it needs.

## Goal

A hub session can hand a task to a new Claude Code worker session on another of Marcel's machines, get the result back on an Angelia channel and stop the worker when all work is done, within limits set on each machine, instead of Marcel starting sessions by hand with tmux and `rc`.

## How a task runs

1. The hub calls `spawn_session` with a machine, a folder key and either a `goal` or a `prompt`.
2. The worker agent on that machine starts Claude Code with Remote Control in its own tmux window in that folder. The session starts on the task at once.
3. With a **goal**, the session keeps working, turn after turn, until the goal is met. With a **prompt**, it does the task once and stops when it thinks it is done.
4. The session posts its result on its own channel: done, failed or blocked, with a short summary.
5. The hub listens on that channel with `wait`. When all its work is done, it stops the worker with `stop_session`.

Marcel can open every session through Remote Control, for example from the Claude app, to follow it or to answer a question.

## Context

* Product: Angelia.NET.
* Builds on [Angelia.NET: let agent sessions message each other](angelia-net-let-agent-sessions-message-each-other.md) (channels), [Angelia.NET: let MCP clients sign in through Keycloak](angelia-net-let-mcp-clients-sign-in-through-keycloak.md) (who the hub is) and [Angelia.NET: let the inbox hook read one inbox with its own key](angelia-net-let-the-inbox-hook-read-one-inbox-with-its-own-key.md) (credentials that can do one thing only).
* Today Marcel starts worker sessions by hand in tmux, or through his `rc` script. That setup has traps: a folder trust prompt blocks an unattended start, a non-interactive shell has no `~/.local/bin` on PATH, and killing the tmux session does not end the processes at once. They become requirements here.
* Starting a session on another machine is remote code execution by design. Product-line ADR-229 (a human stays in control of agent actions) allows it within limits a person set beforehand; here those limits live in each machine's own worker config. ADR-230 (no secrets in storage) and ADR-231 (security boundaries fail closed) also apply. These are product-line ADRs in https://github.com/MarcelRoozekrans/product-line/tree/main/docs/adr.
* Mechanism: a small worker agent on each machine connects out to Angelia, waits for requests and starts each session in its own tmux window, the way Marcel already starts sessions on his VM (Marcel, 2026-12-21). The server holds no SSH keys and no machine needs an open port.
* How `/goal` behaves, from https://code.claude.com/docs/en/goal (read 2026-12-31): after each turn a second model checks whether the condition holds, and Claude goes on when it does not. A condition is at most 4,000 characters. A goal does not change the permission mode, so an unattended goal needs a mode that does not ask, such as `auto`. It works through Remote Control, and only in a folder whose trust is accepted.
* Remote Control needs a claude.ai login on the machine (https://code.claude.com/docs/en/remote-control, read 2026-12-31). An API key or a token from `claude setup-token` does not work. Without that login the session starts with Remote Control off.

## Design

### Who may start a session

* `spawn_session`, `stop_session`, `list_machines` and `list_sessions` need a Keycloak access token. The shared secret and an inbox key are refused, so a leaked secret cannot run code on a machine.
* The server setting `Angelia:Spawn:AllowedClients` names the Keycloak clients whose tokens may use these tools, compared with the token's `azp` claim. Every session signs in as Marcel, so the client is what tells a claude.ai chat from a Claude Code session on a machine. With only `angelia-claude-ai` in the list, a worker session cannot start other sessions. Without the setting, nobody can. A session on a machine can also reach Angelia through the claude.ai connector of its account, and its token then names the client of a claude.ai chat. The agent therefore starts every session with these four tools turned off, whatever the MCP server is called there.
* A caller sees and stops only sessions that its own token subject started.

### Worker keys

* Each machine has its own worker key. The server configuration lists them under `Angelia:Workers`, each with the machine name and the SHA-256 hash of the key, as inbox keys are.
* A worker key is a caller of its own kind. It can only report for its own machine and fetch that machine's requests. It can call no MCP tool.
* The agent talks to endpoints of its own, outside the MCP tool list, so hub sessions do not see them.

### A goal or a prompt

* `spawn_session` takes `machine`, `folder`, an optional `name`, and exactly one of `goal` and `prompt`.
* With `goal`, the session's first input is `/goal` followed by the condition. The agent adds one clause to the condition: it is only met when the result has been posted on the session's channel, or when the session has posted that it is blocked. It also ends when posting keeps failing or is refused, so a session that cannot reach Angelia or may not use it stops instead of running on without end. Together they stay within the 4,000 characters.
* The agent passes the fixed instructions (which channel to use, and which messages to post) as an addition to the system prompt, so they hold for a goal and a prompt alike.
* A goal session does not stop to wait for an answer, because the check after each turn would send it on. It records an open question in its result, goes on with the rest, and posts blocked when nothing is left that it can do.
* (Replaced by v0.6, see the top.) A prompt session that needs an answer posts a waiting message with the question and stays reachable through Remote Control. The hub does not answer questions.
* The text of the hub is only ever text. It cannot become a command line flag, and a `prompt` that starts with `/` is refused, so a hub cannot run other slash commands.

### Messages on the session's channel

* **Waiting:** the question. Only from a prompt session. (Replaced by v0.6, see the top.)
* **Result:** the outcome (done, failed or blocked), a summary, and the open questions if there are any.
* A result can stay away, for example when the session could not reach Angelia. A hub whose `wait` runs out therefore checks `list_sessions`, which shows that no result was posted. The session stays open until it is stopped, so Marcel can look at it through Remote Control.
* A session's channel is an ordinary channel: every caller that may use the channel tools can read it and post on it. The rule that a caller sees only its own sessions is about `list_sessions` and `stop_session`. Sessions therefore put no secrets in a result.

## Scope

**In**

* A worker agent that runs on a Linux machine as a user service, connects out to Angelia, reports that it is online, and handles requests for its machine.
* The worker agent ships as its own Native AOT binary, `Angelia.NET.Agent`, installed per machine as a user service (Marcel, 2026-12-21).
* A worker config per machine, kept on that machine: its name, the worker key, the allowed folders (each under a short key), the maximum number of sessions, the path of the `claude` command, the permission mode for the sessions it starts, the time-out after which it stops a session that posted its result (default 24 h), and the heartbeat interval (default 15 s).
* MCP tools for the hub: `spawn_session`, `list_machines`, `list_sessions` and `stop_session`.
* Sessions that run a goal until it is met, next to sessions that run a prompt once (Marcel, 2026-12-31).
* Each spawned session gets its own Angelia channel.
* After a session has posted its result and the hub has not stopped it within the configured time-out, the worker stops it (Marcel, 2026-12-21).
* The worker reports each session's status (starting, running, failed, stopped) and its Remote Control link when it can be read, and `list_sessions` returns them (Marcel, 2026-12-21).
* The gotchas handled by the worker: a folder whose trust is not accepted beforehand is refused, and the `claude` command is called by its full path from the config, so a non-interactive environment without `~/.local/bin` on PATH still works.

**Out**

* Permissions per channel. They matter once more people than Marcel use the server, and then get a Spec of their own.
* Reaching machines over SSH from the server.
* Approval of each spawn by Marcel. The worker config and the allowed clients are the gate.
* A request that sets a command, flags, a permission mode, environment variables or a path. Only folder keys from the config.
* Headless one-shot runs (`claude -p`).
* A limit on the turns or tokens of a goal. A hub can put one in the condition, such as "or stop after 20 turns".
* Setting up a machine: installing Claude Code, signing in to claude.ai, plugins, the Angelia MCP server, and pre-accepting folder trust. The worker only checks trust.
* opencode workers. They get a Spec of their own.
* Windows and macOS workers.
* Queuing a spawn when a machine is at its maximum. Such a request is refused.

## Acceptance criteria

1. A worker agent with a valid config appears in `list_machines` as online, with its name and its folder keys, within one heartbeat interval of starting. It shows as offline when no heartbeat has arrived for three intervals.
2. A worker agent refuses to start when its config has no worker key, no allowed folders or no `claude` command that exists (fail closed, ADR-231).
3. `spawn_session` on an online machine with an allowed folder starts one Claude Code session with Remote Control in its own tmux window in that folder, with the permission mode from the config, and returns a session id and the session's channel. Its status becomes running.
4. A spawn for an unknown or offline machine, a folder key that is not in that machine's config, or a machine at its maximum number of sessions is refused with a clear error, and nothing is started.
5. A spawn with both or neither of `goal` and `prompt`, with a `prompt` that starts with `/`, with a goal that is too long, or with an unknown field is refused. Text that looks like a command line flag reaches the session as text.
6. A spawn for a folder whose trust is not accepted beforehand is refused with an error that names the folder; no session waits on a trust prompt.
7. A session started with a `goal` runs as an active `/goal` and keeps working without anyone opening it, until its result is posted on its channel. When Angelia cannot be reached to post it, the session stops after a few attempts.
8. A session started with a `prompt` begins at once, and posts a waiting message with its question before it waits for an answer. Replaced by [criterion 4 of the v0.6 Spec](angelia-net-start-a-session-only-when-nothing-is-left-to-ask.md#acceptance-criteria): it still begins at once, and never waits for an answer.
9. When the task ends, the session posts one result message on its channel, and a hub that is in `wait` on that channel receives it. For a session that could not post, `list_sessions` shows that no result was posted.
10. `list_sessions` returns the caller's sessions with their id, machine, folder key, name, status, start time, Remote Control link when it can be read, and whether a result was posted, optionally filtered by machine.
11. `stop_session(id)` stops a session that the caller started by ending its `claude` process and closing its tmux window, and its status becomes stopped. No process of that session is left running. A session that Angelia did not start cannot be stopped.
12. When the worker agent restarts, the sessions still running on its machine are reported again, and sessions that are gone are reported as stopped.
13. The worker agent only makes outbound connections to Angelia, and the Angelia server stores no SSH keys, no machine credentials and no worker keys, only their hashes.
14. The four hub tools refuse the shared secret, an inbox key, a worker key, and a token of a client that is not in `Angelia:Spawn:AllowedClients`. Without that setting they refuse everyone.
15. A worker key can only report and fetch requests for its own machine, and can call no MCP tool. The worker endpoints refuse every other credential.
16. A session that posted its result and was not stopped within the worker's time-out is stopped by the worker in the same way as `stop_session`.
17. By hand: from a claude.ai chat, Marcel hands a goal to the NUC. The session shows up in the Claude app, works until the goal is met and posts its result; the hub receives it with `wait` and stops the session.

## What changed on 2026-12-31

All agreed by Marcel on 2026-12-31.

* **Goals:** `spawn_session` can start a session with `/goal`.
* **Hub access:** only signed-in callers can use the four tools. The first version let the shared secret start sessions.
* **Allowed clients:** only claude.ai chats (`angelia-claude-ai`) may start sessions, so a session on a machine cannot start others when it picks up a bad instruction. Another client can be added in the server configuration.
* **Worker keys:** one per machine instead of one worker secret for all, so a leaked key exposes one machine.
* **Blocked:** a third outcome, because a goal session cannot wait for an answer.
* **Own sessions only:** a caller sees and stops only the sessions of its own subject.

## Open questions

None. How the agent reads a session's Remote Control link was open until [#59](https://github.com/MarcelRoozekrans/Angelia.NET/issues/59): it can be read, but only from a file that Claude Code does not document. The link is therefore optional, and a session without one is found by its name in the Claude app. [How Claude Code behaves when the agent starts it](../agent-notes.md) has the details.

## Tasks

* Milestone: [v0.5: start sessions on your machines from a hub session](https://github.com/MarcelRoozekrans/Angelia.NET/milestone/5)
* [#59](https://github.com/MarcelRoozekrans/Angelia.NET/issues/59) Record how Claude Code runs a goal with Remote Control in tmux (the open question)
* [#60](https://github.com/MarcelRoozekrans/Angelia.NET/issues/60) Let a machine report that it is online with its own worker key, and add list_machines (criteria 1, 13 to 15)
* [#61](https://github.com/MarcelRoozekrans/Angelia.NET/issues/61) Add spawn_session, stop_session and list_sessions (criteria 3 to 5, 10, 11, 14)
* [#62](https://github.com/MarcelRoozekrans/Angelia.NET/issues/62) Add Angelia.NET.Agent, which connects a machine to Angelia (criteria 1, 2, 13)
* [#63](https://github.com/MarcelRoozekrans/Angelia.NET/issues/63) Let the agent start and stop a session with a goal or a prompt (criteria 3, 5 to 9, 11)
* [#64](https://github.com/MarcelRoozekrans/Angelia.NET/issues/64) Keep session status right after restarts, and stop finished sessions (criteria 10, 12, 16)
* [#65](https://github.com/MarcelRoozekrans/Angelia.NET/issues/65) Ship the agent with a release and document how to install it

Criterion 17 is checked by hand after the deploy.

## Status

agreed
