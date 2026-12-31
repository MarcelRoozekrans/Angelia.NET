using System.Text.Json;
using Angelia.NET.Common;
using Angelia.NET.Mcp;
using Angelia.NET.Workers;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Inject;

namespace Angelia.NET.Features.ListMachines;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>Every configured machine. It takes no input and has no expected failure, so it returns the list rather than a Result.</summary>
public readonly record struct ListMachinesQuery : IRequest<IReadOnlyList<Machine>>;

public sealed record ListMachinesResult(IReadOnlyList<Machine> Machines);

[Scoped]
public sealed class ListMachinesHandler(Machines machines) : IRequestHandler<ListMachinesQuery, IReadOnlyList<Machine>>
{
    public ValueTask<IReadOnlyList<Machine>> Handle(ListMachinesQuery query, CancellationToken ct) => ValueTask.FromResult(machines.All);
}

public static class ListMachinesTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "list_machines",
            Description =
                "List the machines that can run a Claude Code session, each with whether it is online and the keys of the " +
                "folders a session can be started in. Needs an access token of a client that is allowed to start sessions.",
            InputSchema = JsonElement.Parse("""{ "type": "object", "properties": {} }"""),
        },
        InvokeAsync,
        SpawnClientsOnly: true);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller _, CancellationToken ct)
    {
        var machines = await services.GetRequiredService<IMediator>().Send(default(ListMachinesQuery), ct).ConfigureAwait(false);
        return ToolResults.Json(new ListMachinesResult(machines), JsonContext.Default.ListMachinesResult);
    }
}
