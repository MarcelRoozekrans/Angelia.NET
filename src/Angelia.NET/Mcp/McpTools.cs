using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Angelia.NET.Mcp;

/// <summary>
/// Runs one MCP tool call. <paramref name="services"/> is the request scope, so a tool
/// resolves <c>IMediator</c> from it and sends its slice's request.
/// </summary>
public delegate ValueTask<CallToolResult> McpToolInvoker(
    IServiceProvider services,
    IDictionary<string, JsonElement>? arguments,
    CancellationToken cancellationToken);

/// <summary>One MCP tool: what <c>tools/list</c> shows and what <c>tools/call</c> runs.</summary>
public sealed record McpTool(Tool Definition, McpToolInvoker Invoke);

/// <summary>
/// The tool list, written out by hand. Each slice under <c>Features/</c> exposes one
/// <see cref="McpTool"/> and adds one line here, the way the template lists its endpoints:
/// no attribute scan and no reflection, so the list is fixed at compile time and safe for
/// Native AOT.
/// </summary>
public static class McpTools
{
    public static IReadOnlyList<McpTool> All { get; } = [];
}
