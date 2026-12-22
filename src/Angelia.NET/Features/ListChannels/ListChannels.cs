using System.Data.Async;
using System.Text.Json;
using Angelia.NET.Common;
using Angelia.NET.Mcp;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Inject;
using ZeroAlloc.ORM;

namespace Angelia.NET.Features.ListChannels;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>
/// Every channel with its last message id and its message count, newest activity first. It takes
/// no input and has no expected failure, so it returns the list rather than a Result.
/// </summary>
public readonly record struct ListChannelsQuery : IRequest<IReadOnlyList<ChannelSummary>>;

/// <param name="Channel">The channel name.</param>
/// <param name="LastId">The id of its newest message.</param>
/// <param name="Count">How many messages it holds.</param>
public sealed record ChannelSummary(string Channel, long LastId, long Count);

public sealed record ListChannelsResult(IReadOnlyList<ChannelSummary> Channels);

[Scoped]
public sealed partial class ListChannelsHandler(IAsyncDbConnection conn)
    : IRequestHandler<ListChannelsQuery, IReadOnlyList<ChannelSummary>>
{
    public async ValueTask<IReadOnlyList<ChannelSummary>> Handle(ListChannelsQuery query, CancellationToken ct) =>
        await ListChannelsAsync(ct).ConfigureAwait(false);

    [Query("""
        SELECT channel, max(id) AS last_id, count(*) AS count
        FROM messages
        GROUP BY channel
        ORDER BY last_id DESC
        """)]
    private partial Task<IReadOnlyList<ChannelSummary>> ListChannelsAsync(CancellationToken ct);
}

public static class ListChannelsTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "list_channels",
            Description = "List every channel with the id of its last message and its message count, newest activity first.",
            InputSchema = JsonElement.Parse("""{ "type": "object", "properties": {} }"""),
        },
        InvokeAsync);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller _, CancellationToken ct)
    {
        var channels = await services.GetRequiredService<IMediator>().Send(default(ListChannelsQuery), ct).ConfigureAwait(false);
        return ToolResults.Json(new ListChannelsResult(channels), JsonContext.Default.ListChannelsResult);
    }
}
