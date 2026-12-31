using System.Reflection;
using Angelia.NET.Security;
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

    public static IServiceCollection AddAngeliaMcpServer(this IServiceCollection services, IReadOnlyList<McpTool> tools, SpawnClients spawnClients)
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

                    var caller = ToolCaller.From(request.User);
                    if (caller.InboxKey is not null && !tool.OpenToInboxKeys)
                    {
                        return ValueTask.FromResult(ToolResults.Error($"An inbox key cannot call '{name}'; it can only read its own inbox."));
                    }

                    // A token without a subject names nobody, and sessions belong to the subject that started them.
                    if (tool.SpawnClientsOnly && !(caller is { ByToken: true, Subject: not null } && spawnClients.Allows(caller.Client)))
                    {
                        return ValueTask.FromResult(ToolResults.Error(
                            $"'{name}' needs an access token of a client that the server allows to start sessions, in Angelia:Spawn:AllowedClients."));
                    }

                    var scope = request.Services
                        ?? throw new InvalidOperationException("The MCP request carries no service provider.");
                    return tool.Invoke(scope, request.Params?.Arguments, caller, cancellationToken);
                };
            })
            // Stateless: every request stands alone, so a client keeps working after the
            // server restarts and no session state has to be kept between calls.
            .WithHttpTransport(options => options.Stateless = true);

        return services;
    }
}
