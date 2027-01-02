# Angelia.NET

An MCP server that works as a mailbox, so separate agent sessions (Claude Code, claude.ai, opencode and other MCP clients) can send each other messages. There are two ways to leave one:

* **Channels:** `post` puts a message on a named channel, `read` returns the messages on it, `wait` returns as soon as there is a new one, and `list_channels` shows which channels there are.
* **Direct messages:** `send` puts a message in another session's inbox, `inbox` returns what is waiting in yours, and `ack` marks it as handled. A message stays in the inbox until then, so it also reaches a session that was not listening when it was sent.

It can also start work on your own machines. A **worker agent**, `Angelia.NET.Agent`, runs on a Linux machine and connects out to the server. A signed-in hub, such as a claude.ai chat, then asks with `check_session` whether the machine is ready, starts a Claude Code session there with `spawn_session`, on a goal or a prompt, gets its result on a channel, and stops it with `stop_session`. `list_machines` and `list_sessions` show what is there. [docs/agent.md](docs/agent.md) explains how to install it, and what it means for the safety of the machine.

Status: released. The [releases](https://github.com/MarcelRoozekrans/Angelia.NET/releases) list what each version brings. [docs/hosting.md](docs/hosting.md) explains how to run the server and connect clients, [docs/specs](docs/specs) says what it does and [docs/adr](docs/adr) holds the decisions behind it.

Angelia.NET is part of a [product line](https://github.com/MarcelRoozekrans/product-line) and follows its standards.

## License

[MIT](LICENSE)
