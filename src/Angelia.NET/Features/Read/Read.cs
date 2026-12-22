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

namespace Angelia.NET.Features.Read;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>
/// The messages of a channel with an id above <see cref="AfterId"/>, in id order, without blocking.
/// <see cref="Limit"/> is clamped to <see cref="MinLimit"/> to <see cref="MaxLimit"/>.
/// </summary>
[Validate]
public readonly record struct ReadQuery(
    [property: DisplayName("channel"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string Channel,
    long AfterId,
    int Limit)
    : IRequest<Result<IReadOnlyList<Message>, ValidationError>>
{
    public const int MinLimit = 1;
    public const int MaxLimit = 200;
    public const int DefaultLimit = 50;
}

public sealed record ReadResult(IReadOnlyList<Message> Messages);

[Scoped]
public sealed partial class ReadHandler(IAsyncDbConnection conn)
    : IRequestHandler<ReadQuery, Result<IReadOnlyList<Message>, ValidationError>>
{
    public async ValueTask<Result<IReadOnlyList<Message>, ValidationError>> Handle(ReadQuery query, CancellationToken ct)
    {
        var limit = Math.Clamp(query.Limit, ReadQuery.MinLimit, ReadQuery.MaxLimit);
        var rows = await ReadMessagesAsync(query.Channel, query.AfterId, limit, ct).ConfigureAwait(false);

        var messages = new Message[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            messages[i] = new Message(row.Id, row.Channel, row.Sender, row.Body, new DateTimeOffset(row.PostedAt, TimeSpan.Zero));
        }

        return Result<IReadOnlyList<Message>, ValidationError>.Success(messages);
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

public static class ReadTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "read",
            Description = "Read the messages of a channel with an id above after_id, oldest first. Does not block.",
            InputSchema = JsonElement.Parse("""
                {
                  "type": "object",
                  "properties": {
                    "channel": { "type": "string", "description": "Channel name." },
                    "after_id": { "type": "integer", "description": "Return messages with an id above this one. 0 reads from the start.", "default": 0 },
                    "limit": { "type": "integer", "description": "The most messages to return, from 1 to 200.", "default": 50, "minimum": 1, "maximum": 200 }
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
        var query = new ReadQuery(
            args.RequiredString("channel"),
            args.OptionalInt64("after_id", 0),
            args.OptionalInt32("limit", ReadQuery.DefaultLimit));
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var result = await services.GetRequiredService<IMediator>().Send(query, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? ToolResults.Json(new ReadResult(result.Value), JsonContext.Default.ReadResult)
            : ToolResults.Error(result.Error);
    }
}
