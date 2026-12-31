using ModelContextProtocol.Protocol;

namespace Angelia.NET.Mcp;

/// <summary>One MCP tool: what <c>tools/list</c> shows and what <c>tools/call</c> runs.</summary>
/// <param name="Definition">What <c>tools/list</c> shows.</param>
/// <param name="Invoke">What <c>tools/call</c> runs.</param>
/// <param name="OpenToInboxKeys">
/// Whether a caller with an inbox key may call the tool. False unless a tool opens itself, and a
/// tool that does must limit the call to the key's own inbox.
/// </param>
public sealed record McpTool(Tool Definition, McpToolInvoker Invoke, bool OpenToInboxKeys = false);
