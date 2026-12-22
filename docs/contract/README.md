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
| `list_channels` | List every channel with the id of its last message and its message count, newest activity first. | none |
| `post` | Post a message to a channel. Returns the message id. | `channel` (string, required), `from` (string, required), `body` (string, required) |
| `read` | Read the messages of a channel with an id above after_id, oldest first. Does not block. | `channel` (string, required), `after_id` (integer), `limit` (integer) |
| `wait` | Long-poll a channel: returns as soon as a message with an id above after_id exists, or an empty list when timeout_seconds runs out. Call it again with the last id you saw to keep listening. | `channel` (string, required), `after_id` (integer), `timeout_seconds` (integer) |
