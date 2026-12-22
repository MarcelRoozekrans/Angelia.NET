using System.Reflection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Angelia.NET.Mcp;

/// <summary>
/// Wires the MCP server over Streamable HTTP with explicit <c>tools/list</c> and
/// <c>tools/call</c> handlers over <see cref="McpTools.All"/>, instead of the SDK's
/// attribute-based <c>WithToolsFromAssembly</c>, which scans the assembly at run time.
/// </summary>
public static class McpServerSetup
{
    public const string ServerName = "Angelia.NET";

    private static readonly string ServerVersion =
        typeof(McpServerSetup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0";

    public static IServiceCollection AddAngeliaMcpServer(this IServiceCollection services, IReadOnlyList<McpTool> tools)
    {
        var byName = tools.ToDictionary(t => t.Definition.Name, StringComparer.Ordinal);
        var list = new ListToolsResult { Tools = [.. tools.Select(t => t.Definition)] };

        services
            .AddMcpServer(options =>
            {
                // The SDK defaults to the entry assembly's name, which is the test host under tests.
                options.ServerInfo = new Implementation { Name = ServerName, Version = ServerVersion };
                options.Handlers.ListToolsHandler = (_, _) => ValueTask.FromResult(list);
                options.Handlers.CallToolHandler = (request, cancellationToken) =>
                {
                    var name = request.Params?.Name ?? string.Empty;
                    if (!byName.TryGetValue(name, out var tool))
                    {
                        throw new McpProtocolException($"Unknown tool: '{name}'", McpErrorCode.InvalidParams);
                    }

                    var scope = request.Services
                        ?? throw new InvalidOperationException("The MCP request carries no service provider.");
                    return tool.Invoke(scope, request.Params?.Arguments, ToolCaller.From(request.User), cancellationToken);
                };
            })
            // Stateless: every request stands alone, so a client keeps working after the
            // server restarts and no session state has to be kept between calls.
            .WithHttpTransport(options => options.Stateless = true);

        return services;
    }
}
