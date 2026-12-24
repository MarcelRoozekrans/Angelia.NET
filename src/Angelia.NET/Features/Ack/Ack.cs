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

namespace Angelia.NET.Features.Ack;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>
/// Marks every message of the inbox (<see cref="Subject"/>, <see cref="Name"/>) with an id up to
/// <see cref="UpToId"/> as handled, and returns the inbox's cursor after that. The cursor only
/// moves forward, and never past the inbox's newest message, so an id that is too high cannot hide
/// a message sent later.
/// </summary>
[Validate]
public readonly record struct AckCommand(
    [property: DisplayName("name"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string Name,
    long UpToId,
    string? Subject)
    : IRequest<Result<long, ValidationError>>;

/// <param name="AckedId">The cursor: every message of the inbox with an id up to this one is handled. 0 when none is.</param>
public sealed record AckResult(long AckedId);

[Scoped]
public sealed partial class AckHandler(IAsyncDbConnection conn)
    : IRequestHandler<AckCommand, Result<long, ValidationError>>
{
    public async ValueTask<Result<long, ValidationError>> Handle(AckCommand cmd, CancellationToken ct) =>
        Result<long, ValidationError>.Success(await AcknowledgeAsync(cmd.Subject, cmd.Name, cmd.UpToId, ct).ConfigureAwait(false));

    // target: up_to_id, lowered to the inbox's newest committed message; no row for an empty inbox.
    // SendGate commits sends in id order, so every message up to that newest one has committed.
    // moved: the upsert keeps the higher of the old and the new cursor, also against a concurrent ack.
    // When nothing moved, because the inbox is empty or up_to_id is not above 0, the cursor stays.
    [Command(
        """
        WITH target AS (
          SELECT LEAST(@upToId, max(m.id)) AS acked_id
          FROM direct_messages m
          WHERE (m.recipient_sub = @subject OR (@subject IS NULL AND m.recipient_sub IS NULL))
            AND m.recipient = @name
          HAVING count(*) > 0
        ), moved AS (
          INSERT INTO inbox_cursors (recipient_sub, recipient, acked_id)
          SELECT @subject, @name, t.acked_id FROM target t WHERE t.acked_id > 0
          ON CONFLICT (recipient_sub, recipient)
          DO UPDATE SET acked_id = GREATEST(inbox_cursors.acked_id, EXCLUDED.acked_id)
          RETURNING acked_id
        )
        SELECT COALESCE(
          (SELECT acked_id FROM moved),
          (SELECT c.acked_id
           FROM inbox_cursors c
           WHERE (c.recipient_sub = @subject OR (@subject IS NULL AND c.recipient_sub IS NULL))
             AND c.recipient = @name),
          0)
        """,
        Kind = CommandKind.Scalar)]
    private partial Task<long> AcknowledgeAsync(string? subject, string name, long upToId, CancellationToken ct);
}

public static class AckTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "ack",
            Description =
                "Acknowledge the messages of your inbox up to up_to_id as handled, so inbox no longer returns them. The " +
                "cursor only moves forward, and never past the inbox's newest message. Returns the new cursor as acked_id.",
            InputSchema = JsonElement.Parse("""
                {
                  "type": "object",
                  "properties": {
                    "name": { "type": "string", "description": "Your inbox name." },
                    "up_to_id": { "type": "integer", "description": "The highest message id you handled." },
                    "subject": { "type": "string", "description": "Only with the shared secret: the token subject whose inbox to acknowledge. A call with an access token always uses its own subject and gets an error when it passes this." }
                  },
                  "required": ["name", "up_to_id"]
                }
                """),
        },
        InvokeAsync);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller caller, CancellationToken ct)
    {
        var args = new ToolArguments(arguments);
        var command = new AckCommand(args.RequiredString("name"), args.RequiredInt64("up_to_id"), args.InboxSubject(caller));
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var result = await services.GetRequiredService<IMediator>().Send(command, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? ToolResults.Json(new AckResult(result.Value), JsonContext.Default.AckResult)
            : ToolResults.Error(result.Error);
    }
}
