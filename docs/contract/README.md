# Angelia.NET interaction contract

What Angelia.NET offers to the outside, generated from the running host (product-line ADR-262). Do not edit these files by hand: `ContractTests` in `tests/Angelia.NET.IntegrationTests` regenerates them and fails CI when they are stale. After a tool change, run:

```sh
ANGELIA_UPDATE_CONTRACT=1 dotnet test tests/Angelia.NET.IntegrationTests --filter FullyQualifiedName~ContractTests
```

## Sign-in

Angelia.NET is an OAuth 2.1 resource server. Its Protected Resource Metadata (RFC 9728), served without authentication at `/.well-known/oauth-protected-resource/mcp` and `/.well-known/oauth-protected-resource`, names the authorization server that issues its access tokens: [oauth-protected-resource.json](oauth-protected-resource.json). `<host>`, `<auth host>` and `<realm>` stand for the deployment's own values. A request to `/mcp` without credentials gets 401 with a `WWW-Authenticate` header whose `resource_metadata` points to this document.

## MCP tools

The `tools/list` result of the MCP server at `/mcp`, over Streamable HTTP: [mcp-tools.json](mcp-tools.json).

| Tool | Description | Arguments |
| --- | --- | --- |
| `ack` | Acknowledge the messages of your inbox up to up_to_id as handled, so inbox no longer returns them. The cursor only moves forward, and never past the inbox's newest message. Returns the new cursor as acked_id. | `name` (string, required), `up_to_id` (integer, required), `subject` (string) |
| `inbox` | Read your inbox: the direct messages not yet acknowledged with ack, oldest first, at most 50, and newest_id, the id of the inbox's newest message. Handle them, call ack with the highest id you handled, and call inbox again until you have acknowledged up to the newest_id of your first call. Returns at once by default; with timeout_seconds it waits up to that long for a message. | `name` (string, required), `timeout_seconds` (integer), `subject` (string) |
| `list_channels` | List every channel with the id of its last message and its message count, newest activity first. | none |
| `list_machines` | List the machines that can run a Claude Code session, each with whether it is online and the keys of the folders a session can be started in. Needs an access token of a client that is allowed to start sessions. | none |
| `post` | Post a message to a channel. Returns the message id. | `channel` (string, required), `from` (string, required), `body` (string, required) |
| `read` | Read the messages of a channel with an id above after_id, oldest first. Does not block. | `channel` (string, required), `after_id` (integer), `limit` (integer) |
| `send` | Send a direct message to another session's inbox, by the inbox name that session reads. It stays there until that session acknowledges it, so the session gets it at its next turn even if it is not listening now. Returns the message id. | `to` (string, required), `from` (string, required), `body` (string, required), `subject` (string) |
| `wait` | Long-poll a channel: returns as soon as a message with an id above after_id exists, or an empty list when timeout_seconds runs out. Call it again with the last id you saw to keep listening. | `channel` (string, required), `after_id` (integer), `timeout_seconds` (integer) |

## Endpoints for agents on machines

The agent on a machine calls these with its worker key, for its own machine only, and no other credential works: [worker-openapi.json](worker-openapi.json). They are not MCP tools.

| Endpoint | Description |
| --- | --- |
| `POST /workers/{machine}/heartbeat` | Report that the agent on the machine is there, with the keys of its folders. A machine is offline after three intervals without a report. |
