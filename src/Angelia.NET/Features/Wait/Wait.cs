using System.Data.Async;
using System.Text.Json;
using Angelia.NET.Common;
using Angelia.NET.Mcp;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Inject;
using ZeroAlloc.Mediator.Validation;
using ZeroAlloc.ORM;
using ZeroAlloc.Results;
using ZeroAlloc.Validation;

namespace Angelia.NET.Features.Wait;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>
/// Long-poll: the messages of a channel with an id above <see cref="AfterId"/>, as soon as there
/// are any, or an empty list after <see cref="Timeout"/>.
/// </summary>
[Validate]
public readonly record struct WaitQuery(
    [property: DisplayName("channel"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string Channel,
    long AfterId,
    TimeSpan Timeout)
    : IRequest<Result<IReadOnlyList<Message>, ValidationError>>
{
    public const int MinTimeoutSeconds = 1;

    /// <summary>Keeps one call under the timeouts MCP clients put on a tool call.</summary>
    public const int MaxTimeoutSeconds = 50;

    public const int DefaultTimeoutSeconds = 30;

    /// <summary>The most messages one wait returns, as <c>read</c>'s default.</summary>
    public const int Limit = 50;

    public static TimeSpan ClampTimeout(long seconds) =>
        TimeSpan.FromSeconds(Math.Clamp(seconds, MinTimeoutSeconds, MaxTimeoutSeconds));
}

public sealed record WaitResult(IReadOnlyList<Message> Messages);

[Scoped]
public sealed partial class WaitHandler(IAsyncDbConnection conn, ChannelSignals signals)
    : IRequestHandler<WaitQuery, Result<IReadOnlyList<Message>, ValidationError>>
{
    public async ValueTask<Result<IReadOnlyList<Message>, ValidationError>> Handle(WaitQuery query, CancellationToken ct)
    {
        var messages = await signals.WaitAsync(
            query.Channel,
            token => ReadAsync(query.Channel, query.AfterId, token),
            query.Timeout,
            ct).ConfigureAwait(false);
        return Result<IReadOnlyList<Message>, ValidationError>.Success(messages);
    }

    private async ValueTask<IReadOnlyList<Message>> ReadAsync(string channel, long afterId, CancellationToken ct)
    {
        var rows = await ReadMessagesAsync(channel, afterId, WaitQuery.Limit, ct).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return [];
        }

        var messages = new Message[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            messages[i] = new Message(row.Id, row.Channel, row.Sender, row.Body, new DateTimeOffset(row.PostedAt, TimeSpan.Zero));
        }

        return messages;
    }

    [Query("""
        SELECT id, channel, sender, body, posted_at
        FROM messages
        WHERE channel = @channel AND id > @afterId
        ORDER BY id
        LIMIT @limit
        """)]
    private partial Task<IReadOnlyList<MessageRow>> ReadMessagesAsync(string channel, long afterId, int limit, CancellationToken ct);

    private sealed record MessageRow(long Id, string Channel, string Sender, string Body, DateTime PostedAt);
}

public static class WaitTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "wait",
            Description =
                "Long-poll a channel: returns as soon as a message with an id above after_id exists, or an empty list " +
                "when timeout_seconds runs out. Call it again with the last id you saw to keep listening.",
            InputSchema = JsonElement.Parse("""
                {
                  "type": "object",
                  "properties": {
                    "channel": { "type": "string", "description": "Channel name." },
                    "after_id": { "type": "integer", "description": "Wait for messages with an id above this one. 0 means any message.", "default": 0 },
                    "timeout_seconds": { "type": "integer", "description": "How long to wait, from 1 to 50 seconds.", "default": 30, "minimum": 1, "maximum": 50 }
                  },
                  "required": ["channel"]
                }
                """),
        },
        InvokeAsync);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller _, CancellationToken ct)
    {
        var args = new ToolArguments(arguments);
        var query = new WaitQuery(
            args.RequiredString("channel"),
            args.OptionalInt64("after_id", 0),
            WaitQuery.ClampTimeout(args.OptionalInt64("timeout_seconds", WaitQuery.DefaultTimeoutSeconds)));
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var result = await services.GetRequiredService<IMediator>().Send(query, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? ToolResults.Json(new WaitResult(result.Value), JsonContext.Default.WaitResult)
            : ToolResults.Error(result.Error);
    }
}
