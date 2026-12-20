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
