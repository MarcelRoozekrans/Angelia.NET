using ModelContextProtocol.Protocol;

namespace Angelia.NET.Mcp;

/// <summary>One MCP tool: what <c>tools/list</c> shows and what <c>tools/call</c> runs.</summary>
public sealed record McpTool(Tool Definition, McpToolInvoker Invoke);
